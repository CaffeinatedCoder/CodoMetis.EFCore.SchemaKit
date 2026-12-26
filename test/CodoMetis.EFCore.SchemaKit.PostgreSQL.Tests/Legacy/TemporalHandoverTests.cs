using CodoMetis.EFCore.SchemaKit.Tests.Harness;
using CodoMetis.EFCore.SchemaKit.PostgreSQL.Tests.Harness;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Metadata;
using Microsoft.EntityFrameworkCore.Metadata.Conventions.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.EntityFrameworkCore.Migrations.Operations;
using NpgsqlTypes;

// The consumer's own namespace, as in LegacyFixture.cs: the entity types the fixture's
// ScaffoldedOtherKinds snapshot names, as test/Fixtures/ComplexIndexes5x/Generator/OtherKinds.cs
// declares them.
namespace Legacy5x
{
    public sealed class Address
    {
        public string City { get; set; } = "";
        public string Zip { get; set; } = "";
    }

    public sealed class Customer
    {
        public int Id { get; set; }
        public Address Address { get; set; } = new();
    }

    public sealed class Supplier
    {
        public int Id { get; set; }
        public Address Address { get; set; } = new();
    }

    public sealed class Tariff
    {
        public int Id { get; set; }
        public int ProductId { get; set; }
        public NpgsqlRange<DateOnly> Valid { get; set; }
    }

    /// <summary>A period of a multirange, which Npgsql maps from an array of ranges.</summary>
    public sealed class Season
    {
        public int Id { get; set; }
        public int ProductId { get; set; }
        public NpgsqlRange<DateOnly>[] Open { get; set; } = [];
    }
}

namespace CodoMetis.EFCore.SchemaKit.PostgreSQL.Tests.Legacy
{
    using Legacy5x;

    /// <summary>
    /// A project that comes from 5.x with a temporal constraint (#18): the snapshot the published
    /// 5.6.0 scaffolded for <c>HasTemporalConstraint(x =&gt; x.ProductId, x =&gt; x.Valid)</c> on
    /// <c>Tariff</c>, against the model moved to Npgsql's own <c>WithoutOverlaps()</c>. Decided by
    /// the maintainer on 2026-12-21: one documented migration, a drop and a create, and no
    /// matcher that takes EF Core's operation out of the diff.
    /// </summary>
    [TestClass]
    [DoNotParallelize]
    public sealed class TemporalHandoverTests
    {
        /// <summary>The model of the fixture with the temporal constraint moved to Npgsql's key, and the two indexes declared here.</summary>
        public sealed class Native : ITestModel
        {
            public static void Build(ModelBuilder modelBuilder)
            {
                Indexes(modelBuilder);
                modelBuilder.Entity<Tariff>().HasAlternateKey(x => new { x.ProductId, x.Valid }).WithoutOverlaps();
            }

            /// <summary>The fixture's two indexes, which #218 reads and which diff to nothing.</summary>
            public static void Indexes(ModelBuilder modelBuilder)
            {
                modelBuilder.Entity<Customer>(customer =>
                {
                    customer.ToTable("Customer");
                    customer.ComplexProperty(x => x.Address);
                    customer.DeclarePostgres(pg => [pg.BTree(x => x.Address.City)]);
                });
                modelBuilder.Entity<Supplier>(supplier =>
                {
                    supplier.ToTable("Supplier");
                    supplier.ComplexProperty(x => x.Address);
                    supplier.DeclarePostgres(pg => [pg.Unique(x => x.Address.Zip)]);
                });
                modelBuilder.Entity<Tariff>().ToTable("Tariff");
            }
        }

        /// <summary>The same with the period kept a column that can change: an exclusion constraint declared here in its place.</summary>
        public sealed class AsExclusion : ITestModel
        {
            public static void Build(ModelBuilder modelBuilder)
            {
                Native.Indexes(modelBuilder);
                modelBuilder.Entity<Tariff>().DeclarePostgres(pg => [pg.Exclusion(pg.Equal(x => x.ProductId).Overlaps(x => x.Valid), name: "AK_Tariff_ProductId_Valid")]);
            }
        }

        /// <summary>The same with nothing in the temporal constraint's place.</summary>
        public sealed class Nothing : ITestModel
        {
            public static void Build(ModelBuilder modelBuilder) => Native.Indexes(modelBuilder);
        }

        /// <summary>A context wired as a consumer of <c>WithoutOverlaps()</c> has to wire it: Npgsql refuses the key below PostgreSQL 18.</summary>
        internal static Moved<TModel> Context<TModel>(string? connection = null)
            where TModel : ITestModel
            => new(new DbContextOptionsBuilder<Moved<TModel>>()
                .ConfigureWarnings(w => w.Ignore(CoreEventId.ManyServiceProvidersCreatedWarning))
                .UseNpgsql(connection ?? Contexts.Offline, o => o.UseSchemaKit().SetPostgresVersion(18, 0))
                .Options);

        /// <summary>The first migration after the move, from the fixture's snapshot to <typeparamref name="TModel" />, and its way back.</summary>
        internal static (IReadOnlyList<MigrationOperation> Up, IReadOnlyList<MigrationOperation> Down) Operations<TModel>()
            where TModel : ITestModel
        {
            using var context = Context<TModel>();
            var differ = context.GetService<IMigrationsModelDiffer>();
            var snapshot = LegacyFixture.Prepare(context, LegacyFixture.OtherKinds);
            var model = context.Relational();

            return (differ.GetDifferences(snapshot, model), differ.GetDifferences(model, snapshot));
        }

        private static (List<string> Up, List<string> Down) Migration<TModel>()
            where TModel : ITestModel
        {
            var (up, down) = Operations<TModel>();
            using var context = Context<TModel>();
            var generator = context.GetService<IMigrationsSqlGenerator>();

            return (Sql(up, context.GetService<IDesignTimeModel>().Model), Sql(down, LegacyFixture.Prepare(context, LegacyFixture.OtherKinds).Model));

            List<string> Sql(IReadOnlyList<MigrationOperation> operations, IModel target)
                => [.. generator.Generate(operations, target).Select(command => command.CommandText.Trim())];
        }

        private const string Drop = """ALTER TABLE "Tariff" DROP CONSTRAINT "AK_Tariff_ProductId_Valid";""";

        /// <summary>What 5.6.0 wrote into the fixture's migration, and Npgsql writes for the key: the same text.</summary>
        private const string Create = """ALTER TABLE "Tariff" ADD CONSTRAINT "AK_Tariff_ProductId_Valid" UNIQUE ("ProductId", "Valid" WITHOUT OVERLAPS);""";

        /// <summary>
        /// The first migration after the move, statement by statement. SchemaKit reads 5.x's
        /// constraint out of the snapshot and drops it ahead of EF Core's operations; EF Core
        /// creates its own key under the same name, which it does not know is there, with the
        /// <c>btree_gist</c> Npgsql's convention adds to the model for it. 5.x's snapshot does
        /// not hold the extension (5.x wrote it into the migration), so EF Core writes it: on a
        /// database 5.x built it is there and the statement does nothing. Down drops EF Core's key
        /// and creates 5.x's constraint again as 5.x wrote it, behind the extension, which the
        /// planner ensures first for what it creates.
        /// </summary>
        [TestMethod]
        public void Moving_a_temporal_constraint_to_WithoutOverlaps_drops_and_creates_it_under_the_same_name()
        {
            var (up, down) = Migration<Native>();

            Assert.AreEqual(string.Join("\n", Drop, "CREATE EXTENSION IF NOT EXISTS btree_gist CASCADE;", Create), string.Join("\n", up));
            Assert.AreEqual(string.Join("\n", "CREATE EXTENSION IF NOT EXISTS btree_gist;", Drop, Create), string.Join("\n", down));
        }

        /// <summary>The premise of the text above: what 5.6.0 scaffolded for the constraint is the statement Npgsql writes for the key.</summary>
        [TestMethod]
        public void The_statement_5x_scaffolded_is_the_one_Npgsql_writes_for_the_key()
            => Assert.AreEqual(Create.TrimEnd(';'), LegacyFixture.OtherKindsMigration.Up.OfType<SqlOperation>().Last().Sql.TrimEnd(';'));

        /// <summary>The key with the name the constraint had in 5.x.</summary>
        public sealed class NativeNamed : ITestModel
        {
            public static void Build(ModelBuilder modelBuilder)
            {
                Native.Indexes(modelBuilder);
                modelBuilder.Entity<Tariff>().HasAlternateKey(x => new { x.ProductId, x.Valid }).WithoutOverlaps().HasName("tariff_no_overlap");
            }
        }

        /// <summary>A constraint 5.x gave a name, <c>HasTemporalConstraint(…, name: "…")</c>, keeps it with <c>HasName</c> on the key.</summary>
        [TestMethod]
        public void A_name_given_to_5x_is_the_keys_name()
        {
            using var context = Context<NativeNamed>();
            var builder = new ModelBuilder(context.GetService<IConventionSetBuilder>().CreateConventionSet());
            Native.Indexes(builder);
            builder.Entity<Tariff>().HasAnnotation("CustomTemporal:Constraints", """[{"keys":["ProductId"],"period":"Valid","name":"tariff_no_overlap"}]""");

            var up = context.GetService<IMigrationsModelDiffer>().GetDifferences(LegacyFixture.Prepare(context, builder.FinalizeModel()), context.Relational());

            CollectionAssert.AreEqual(
                new[]
                {
                    "ALTER TABLE \"Tariff\" DROP CONSTRAINT tariff_no_overlap;",
                    "CREATE EXTENSION IF NOT EXISTS btree_gist CASCADE;",
                    "ALTER TABLE \"Tariff\" ADD CONSTRAINT tariff_no_overlap UNIQUE (\"ProductId\", \"Valid\" WITHOUT OVERLAPS);",
                },
                context.GetService<IMigrationsSqlGenerator>().Generate(up, context.GetService<IDesignTimeModel>().Model).Select(c => c.CommandText.Trim()).ToList());
        }

        /// <summary>
        /// A period that has to change stays a column with an exclusion constraint declared here:
        /// 5.x's constraint is dropped ahead of EF Core's operations and the exclusion constraint
        /// is created after them under the same name.
        /// </summary>
        [TestMethod]
        public void Moving_it_to_an_exclusion_constraint_drops_it_and_creates_the_exclusion_constraint()
        {
            var (up, down) = Migration<AsExclusion>();

            CollectionAssert.AreEqual(
                new[]
                {
                    "CREATE EXTENSION IF NOT EXISTS btree_gist;",
                    Drop,
                    """ALTER TABLE "Tariff" ADD CONSTRAINT "AK_Tariff_ProductId_Valid" EXCLUDE USING gist ("ProductId" WITH =, "Valid" WITH &&);""",
                },
                up);
            CollectionAssert.AreEqual(new[] { "CREATE EXTENSION IF NOT EXISTS btree_gist;", Drop, Create }, down);
        }

        /// <summary>The same with the drop confirmed (#479).</summary>
        public sealed class LetGo : ITestModel
        {
            public static void Build(ModelBuilder modelBuilder)
            {
                Native.Indexes(modelBuilder);
                modelBuilder.Entity<Legacy5x.Tariff>().AcknowledgeLegacyDrop("AK_Tariff_ProductId_Valid");
            }
        }

        /// <summary>
        /// With nothing declared in its place the constraint is not dropped until the model says it
        /// may go (#479): the call that declared it went with 5.x, so a replacement that was
        /// forgotten looks the same.
        /// </summary>
        [TestMethod]
        public void With_nothing_in_its_place_the_constraint_is_dropped_only_when_the_model_lets_it_go()
        {
            var refused = Assert.ThrowsExactly<InvalidOperationException>(() => Migration<Nothing>());
            StringAssert.Contains(refused.Message, "'AK_Tariff_ProductId_Valid' on the table 'Tariff'");
            StringAssert.Contains(refused.Message, """modelBuilder.Entity<global::Legacy5x.Tariff>().AcknowledgeLegacyDrop("AK_Tariff_ProductId_Valid");""");

            var (up, down) = Migration<LetGo>();

            CollectionAssert.AreEqual(new[] { Drop }, up);
            CollectionAssert.AreEqual(new[] { "CREATE EXTENSION IF NOT EXISTS btree_gist;", Create }, down);
        }

        /// <summary>
        /// What the native key costs the application, which no snapshot says: EF Core refuses to
        /// change a key property of a tracked entity, the period included. 5.x's period was a
        /// column like any other. The guide names the exclusion constraint for such a period.
        /// </summary>
        [TestMethod]
        public void The_native_keys_period_cannot_be_changed_on_a_tracked_entity()
        {
            using var context = Context<Native>();
            var tariff = new Tariff { Id = 1, ProductId = 7, Valid = new NpgsqlRange<DateOnly>(new DateOnly(2026, 1, 1), new DateOnly(2026, 2, 1)) };
            context.Attach(tariff);
            tariff.Valid = new NpgsqlRange<DateOnly>(new DateOnly(2026, 1, 1), new DateOnly(2026, 3, 1));

            var refused = Assert.ThrowsExactly<InvalidOperationException>(() => context.ChangeTracker.DetectChanges());
            StringAssert.Contains(refused.Message, "The property 'Tariff.Valid' is part of a key and so cannot be modified");
        }

        /// <summary>What the guide says to wire: without the version Npgsql rejects the key where the model is built.</summary>
        [TestMethod]
        public void Without_PostgreSQL_18_stated_Npgsql_rejects_the_key()
        {
            using var context = LegacyFixture.Context<Native>();

            var refused = Assert.ThrowsExactly<InvalidOperationException>(() => _ = context.Model);
            StringAssert.Contains(refused.Message, "requires PostgreSQL 18.0 or later");
        }

        /// <summary>A multirange period has no native key: Npgsql refuses it where the model is built. An exclusion constraint takes it.</summary>
        [TestMethod]
        public void A_multirange_period_has_no_native_key()
        {
            using var context = Context<MultirangeKey>();

            var refused = Assert.ThrowsExactly<InvalidOperationException>(() => _ = context.Model);
            StringAssert.Contains(refused.Message, "requires the last column to be a PostgreSQL range type");
        }

        public sealed class MultirangeKey : ITestModel
        {
            public static void Build(ModelBuilder modelBuilder)
                => modelBuilder.Entity<Season>().HasAlternateKey(x => new { x.ProductId, x.Open }).WithoutOverlaps();
        }

        /// <summary>The kernel's guard of #93 is still what a snapshot meets on a context without the package: held by the kernel's <c>UnreadLegacyAnnotationTests</c> on the three providers.</summary>
        [TestMethod]
        public void The_snapshot_is_read_and_not_refused_with_the_package()
        {
            using var context = Context<Native>();

            Assert.IsTrue(context.GetService<IMigrationsModelDiffer>().HasDifferences(LegacyFixture.Prepare(context, LegacyFixture.OtherKinds), context.Relational()));
        }

        // What 5.x's format holds and this version reads, row by row. Each row is a snapshot
        // whose Tariff holds the annotation as written; anything else is refused by name.
        private static List<string> DiffFrom(string annotation)
        {
            using var plain = Context<Nothing>();
            var builder = new ModelBuilder(plain.GetService<IConventionSetBuilder>().CreateConventionSet());
            Native.Indexes(builder);
            builder.Entity<Tariff>().HasAnnotation("CustomTemporal:Constraints", annotation);

            var stored = builder.FinalizeModel();
            using var context = LegacyFixture.Confirmed<Nothing>(now => LegacyFixture.Prepare(now, stored));
            var operations = context.GetService<IMigrationsModelDiffer>().GetDifferences(LegacyFixture.Prepare(context, stored), context.Relational());
            return [.. context.GetService<IMigrationsSqlGenerator>().Generate(operations, context.GetService<IDesignTimeModel>().Model).Select(c => c.CommandText.Trim())];
        }

        [TestMethod]
        [DataRow("""[{"keys":["ProductId"],"period":"Valid"}]""", """ALTER TABLE "Tariff" DROP CONSTRAINT "AK_Tariff_ProductId_Valid";""")]
        [DataRow("""[{"keys":["ProductId"],"period":"Valid","name":"tariff_no_overlap"}]""", "ALTER TABLE \"Tariff\" DROP CONSTRAINT tariff_no_overlap;")]
        [DataRow("""[{"keys":["Id","ProductId"],"period":"Valid"}]""", """ALTER TABLE "Tariff" DROP CONSTRAINT "AK_Tariff_Id_ProductId_Valid";""")]
        public void What_5x_stored_is_read_and_dropped(string annotation, string drop)
            => CollectionAssert.AreEqual(new[] { drop }, DiffFrom(annotation));

        [TestMethod]
        [DataRow("", DisplayName = "empty")]
        [DataRow("[]", DisplayName = "an empty list")]
        public void What_holds_no_constraint_is_none(string annotation)
            => CollectionAssert.AreEqual(Array.Empty<string>(), DiffFrom(annotation));

        [TestMethod]
        [DataRow("""{"keys":["ProductId"],"period":"Valid"}""", "it is not a list")]
        [DataRow("""[{"keys":["ProductId"],"period":"Valid","where":"x"}]""", "a constraint holds 'where'")]
        [DataRow("""[{"keys":[],"period":"Valid"}]""", "a constraint has no keys")]
        [DataRow("""[{"keys":["ProductId"]}]""", "a constraint has no period")]
        [DataRow("""[{"keys":["ProductId","Valid"],"period":"Valid"}]""", "the period 'Valid' is among the keys")]
        [DataRow("""[{"keys":[7],"period":"Valid"}]""", "a key is not a property path")]
        [DataRow("""[{"keys":["ProductId"],"period":"Valid","name":7}]""", "a constraint holds 'name' as Number")]
        [DataRow("[{\"keys\":[\"ProductId\"],\"period\":\"Valid\"", "")]
        public void What_5x_did_not_write_is_refused_by_name(string annotation, string why)
        {
            var refused = Assert.ThrowsExactly<InvalidOperationException>(() => DiffFrom(annotation));

            StringAssert.StartsWith(refused.Message, "The model snapshot holds the temporal constraints of Tariff as EFCore.ComplexIndexes 5.x stored them, and they cannot be read: ");
            StringAssert.Contains(refused.Message, why);
        }

        private const string SealedCrates = "crates_that_were_sealed_by_customs_before_departure";

        internal static void Hierarchy(ModelBuilder modelBuilder)
        {
            modelBuilder.Entity<Legacy5x.Leaving.Crate>(e =>
            {
                e.UseTpcMappingStrategy().ToTable("crates");
                e.Property<NpgsqlRange<DateOnly>>("During");
            });
            modelBuilder.Entity<Legacy5x.Leaving.SealedCrate>().ToTable(SealedCrates);
        }

        /// <summary>The same, which says that the constraints of these names may go (#479): the root speaks for every table of the hierarchy.</summary>
        internal static Action<ModelBuilder> Left(params string[] names) => modelBuilder =>
        {
            Hierarchy(modelBuilder);
            modelBuilder.Entity<Legacy5x.Leaving.Crate>().AcknowledgeLegacyDrop(names);
        };

        /// <summary>The same with the annotation 5.6.0 left for a constraint on the root.</summary>
        /// <param name="name">What it stored of the name: nothing, or <c>,"name":"…"</c>.</param>
        internal static Action<ModelBuilder> Held(string name) => modelBuilder =>
        {
            Hierarchy(modelBuilder);
            modelBuilder.HasAnnotation("CustomIndex:RenderingVersion", 3);
            modelBuilder.Entity<Legacy5x.Leaving.Crate>().HasAnnotation("CustomTemporal:Constraints", $$"""[{"keys":["DepotId"],"period":"During"{{name}}}]""");
        };

        /// <summary>
        /// A temporal constraint on a TPC type with derived types, in every table of the hierarchy from
        /// 5.5.0 on (#554). The names are the ones the published 5.6.0 wrote for the same tables, the
        /// one it shortened included, and what Down creates is its statement.
        /// </summary>
        [TestMethod]
        [DataRow(""","name":"ak" """, "ak", "ak_crates_that_were_sealed_by_customs_before_departure")]
        [DataRow("", "\"AK_crates_DepotId_During\"", "\"AK_crates_that_were_sealed_by_customs_before_departure_DepotId~\"")]
        public void One_on_a_TPC_root_is_dropped_from_every_table_under_the_name_5x_gave_it(string name, string root, string copy)
        {
            static void Npgsql(DbContextOptionsBuilder<ModelOf> options) => options.UseNpgsql(Contexts.Offline, o => o.UseSchemaKit());

            using var without = Leaving.Context(Npgsql, Left(root.Trim('"'), copy.Trim('"')));
            var answers = Leaving.Ask(without, Leaving.Written(Npgsql, Held(name)));
            foreach (var answer in answers) Assert.IsNull(answer.Refusal, $"{answer.Way}: {answer.Refusal}");

            CollectionAssert.AreEquivalent(new[] { $"ALTER TABLE crates DROP CONSTRAINT {root};", $"ALTER TABLE {SealedCrates} DROP CONSTRAINT {copy};" }, answers[0].Shape.ToList());
            CollectionAssert.IsSubsetOf(
                new[]
                {
                    $"ALTER TABLE crates ADD CONSTRAINT {root} UNIQUE (\"DepotId\", \"During\" WITHOUT OVERLAPS);",
                    $"ALTER TABLE {SealedCrates} ADD CONSTRAINT {copy} UNIQUE (\"DepotId\", \"During\" WITHOUT OVERLAPS);",
                },
                answers[1].Shape.ToList());
        }
    }
}
