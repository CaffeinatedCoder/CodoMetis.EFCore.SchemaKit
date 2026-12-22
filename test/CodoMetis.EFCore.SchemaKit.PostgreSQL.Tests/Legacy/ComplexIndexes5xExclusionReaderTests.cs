using CodoMetis.EFCore.SchemaKit.PostgreSQL.Tests.Harness;
using Legacy5x;
using Microsoft.EntityFrameworkCore;

namespace CodoMetis.EFCore.SchemaKit.PostgreSQL.Tests.Legacy;

/// <summary>
/// What 5.x could store and the fixture does not hold. Each annotation is written as 5.x's
/// serializer wrote it: a null left out, a deferral that is false left out.
/// </summary>
[TestClass]
public sealed class ComplexIndexes5xExclusionReaderTests
{
    private const string Annotation = "CustomExclusion:Constraints";

    private static List<string> Diff<TModel>(string json)
        where TModel : ITestModel
        => LegacyFixture.DiffFrom<TModel>(source => source.Entity<Slot>().HasAnnotation(Annotation, json)).Shape();

    [TestMethod]
    public void An_empty_annotation_holds_no_constraint()
        => CollectionAssert.AreEqual(Array.Empty<string>(), Diff<MovedModels.SlotAlone>(""));

    [TestMethod]
    public void An_empty_list_holds_no_constraint()
        => CollectionAssert.AreEqual(Array.Empty<string>(), Diff<MovedModels.SlotAlone>("[]"));

    /// <summary>
    /// 5.x wrote the method as it was given, and wrote INITIALLY DEFERRED for a deferrable
    /// constraint only. Both are read as the database has them.
    /// </summary>
    [TestMethod]
    [DataRow("""[{"parts":[{"path":"During","op":"&&"}]}]""")]
    [DataRow("""[{"parts":[{"path":"During","op":"&&"}],"method":"gist"}]""")]
    [DataRow("""[{"parts":[{"path":"During","op":"&&"}],"method":"GIST"}]""")]
    [DataRow("""[{"parts":[{"path":"During","op":"&&"}],"initiallyDeferred":true}]""")]
    [DataRow("""[{"parts":[{"path":"During","op":" && "}]}]""")]
    [DataRow("""[{"parts":[{"path":"During","op":"OPERATOR(pg_catalog.&&)"}]}]""")]
    [DataRow("""[{"parts":[{"path":"During","op":"operator ( PG_CATALOG . && )"}]}]""")]
    [DataRow("""[{"parts":[{"path":"During","op":"OPERATOR(\"pg_catalog\".&&)"}]}]""")]
    [DataRow("""[{"parts":[{"path":"During","op":"OPERATOR(&&)"}]}]""")]
    public void The_same_constraint_however_5x_stored_it_is_no_operations(string json)
        => CollectionAssert.AreEqual(Array.Empty<string>(), Diff<MovedModels.SlotUnderGist>(json));

    [TestMethod]
    public void A_deferrable_constraint_is_one_checked_at_once()
    {
        const string deferrable = """[{"parts":[{"path":"During","op":"&&"}],"deferrable":true}]""";

        CollectionAssert.AreEqual(Array.Empty<string>(), Diff<MovedModels.SlotUnderGistDeferrable>(deferrable));
        CollectionAssert.AreEqual(
            new[]
            {
                """ALTER TABLE "Slot" DROP CONSTRAINT "EX_Slot_During";""",
                """ALTER TABLE "Slot" ADD CONSTRAINT "EX_Slot_During" EXCLUDE USING gist ("During" WITH &&);""",
            },
            Diff<MovedModels.SlotUnderGist>(deferrable));
    }

    /// <summary>
    /// The statements of a rebuild show the target alone, so they are the same whatever was read.
    /// What was read shows against the model that declares it: no operations (#107).
    /// </summary>
    [TestMethod]
    public void A_deferrable_constraint_checked_at_commit_is_not_one_checked_at_once()
    {
        const string deferred = """[{"parts":[{"path":"During","op":"&&"}],"deferrable":true,"initiallyDeferred":true}]""";

        CollectionAssert.AreEqual(Array.Empty<string>(), Diff<MovedModels.SlotUnderGistDeferred>(deferred));
        CollectionAssert.AreEqual(
            new[]
            {
                """ALTER TABLE "Slot" DROP CONSTRAINT "EX_Slot_During";""",
                """ALTER TABLE "Slot" ADD CONSTRAINT "EX_Slot_During" EXCLUDE USING gist ("During" WITH &&) DEFERRABLE;""",
            },
            Diff<MovedModels.SlotUnderGistDeferrable>(deferred));
    }

    /// <summary>
    /// Whether 5.x translated a filter or took it as text, its format does not say, so a filter
    /// may name a column outside a placeholder. It is read as SQL written by hand: the constraint
    /// reads the whole table, and a column that is dropped has the constraint out of its way.
    /// Read as a package's own text, the migration would drop the column under a constraint
    /// whose condition reads it, which PostgreSQL refuses (2BP01).
    /// </summary>
    [TestMethod]
    public void A_filter_of_5x_may_read_a_column_it_does_not_name_by_a_path()
    {
        const string filtered = """[{"parts":[{"path":"During","op":"&&"}],"filter":"\"Note\" <> ''"}]""";

        var operations = LegacyFixture.DiffFrom<SlotWithTheSameFilter>(source => source.Entity<Slot>(slot =>
        {
            slot.Property<string>("Note");
            slot.HasAnnotation(Annotation, filtered);
        })).Shape();

        CollectionAssert.AreEqual(
            new[]
            {
                """ALTER TABLE "Slot" DROP CONSTRAINT "EX_Slot_During";""",
                "DropColumnOperation",
                """ALTER TABLE "Slot" ADD CONSTRAINT "EX_Slot_During" EXCLUDE USING gist ("During" WITH &&) WHERE ("Note" <> '');""",
            },
            operations);
    }

    /// <summary>The constraint 5.x left, declared with the same condition, on a table that no longer has the column the condition names.</summary>
    private sealed class SlotWithTheSameFilter : ITestModel
    {
        public static void Build(ModelBuilder modelBuilder)
            => modelBuilder.Entity<Slot>().DeclarePostgres(pg =>
                [pg.Exclusion(pg.Overlaps(x => x.During)).Map(d => d with { Where = new Predicate(SqlTemplate.Raw("\"Note\" <> ''")) })]);
    }

    /// <summary>The constraint is in the database. A reader that passed over it would have the next migration create it again.</summary>
    [TestMethod]
    [DataRow("""[{"parts":[{"path":"Id","op":"="}]}]""", "whose elements are all compared with '='")]
    [DataRow("""[{"parts":[{"path":"During","op":"&&"}],"method":"btree"}]""", "uses the access method 'btree'")]
    [DataRow("""[{"parts":[{"path":"Id","op":"="},{"path":"During","op":"&&"}],"method":"spgist"}]""", "uses the access method 'spgist'")]
    [DataRow("""[{"parts":[{"path":"During","op":"OPERATOR(ext.&&)"}]}]""", "compares an element by 'OPERATOR(ext.&&)'")]
    [DataRow("""[{"parts":[{"path":"During","op":"OPERATOR(\"PG_CATALOG\".&&)"}],"name":"ex"}]""", "exclusion constraint of Slot (ex) from")]
    [DataRow("""[{"parts":[{"path":"During","op":"&& /* any */"}]}]""", "compares an element by '&& /* any */'")]
    [DataRow("""[{"parts":[{"path":"During","op":"&&--"}]}]""", "compares an element by '&&--'")]
    public void What_PgExclusion_cannot_say_is_refused_by_what_it_is(string json, string expected)
    {
        var refused = Assert.ThrowsExactly<InvalidOperationException>(() => Diff<MovedModels.SlotAlone>(json));

        StringAssert.Contains(refused.Message, "exclusion constraint of Slot");
        StringAssert.Contains(refused.Message, expected);
        StringAssert.Contains(refused.Message, "in the 5.x project");
    }

    /// <summary>Nothing 5.x wrote looks like these. Each would otherwise be read as a constraint other than the one stored.</summary>
    [TestMethod]
    [DataRow("nonsense", "cannot be read")]
    [DataRow("{}", "it is not a list")]
    [DataRow("[[]]", "a constraint is not an object")]
    [DataRow("[{}]", "a constraint has no parts")]
    [DataRow("""[{"parts":[]}]""", "a constraint has no parts")]
    [DataRow("""[{"parts":"During"}]""", "a constraint holds 'parts'")]
    [DataRow("""[{"parts":[{"path":"During","op":"&&"}],"include":["Id"]}]""", "a constraint holds 'include'")]
    [DataRow("""[{"parts":[{"path":"During","op":"&&"}],"name":null}]""", "'name' is not text")]
    [DataRow("""[{"parts":[{"path":"During","op":"&&"}],"deferrable":"yes"}]""", "'deferrable' is neither true nor false")]
    [DataRow("""[{"parts":["During"]}]""", "a part is not an object")]
    [DataRow("""[{"parts":[{"path":"During","op":"&&","opclass":"range_ops"}]}]""", "a part holds 'opclass'")]
    [DataRow("""[{"parts":[{"path":"During","expr":"\"During\"","op":"&&"}]}]""", "exactly one of 'path' and 'expr'")]
    [DataRow("""[{"parts":[{"op":"&&"}]}]""", "exactly one of 'path' and 'expr'")]
    [DataRow("""[{"parts":[{"path":"During"}]}]""", "a part has no 'op'")]
    [DataRow("""[{"parts":[{"path":"During","op":" "}]}]""", "a part has no 'op'")]
    public void An_annotation_5x_did_not_write_is_refused(string json, string expected)
    {
        var refused = Assert.ThrowsExactly<InvalidOperationException>(() => Diff<MovedModels.SlotAlone>(json));

        StringAssert.Contains(refused.Message, "The model snapshot holds the exclusion constraints of Slot");
        StringAssert.Contains(refused.Message, expected);
    }

    /// <summary>
    /// From 5.5.0 on (rendering version 3), 5.x gave every table of a TPC hierarchy a copy of the
    /// root's constraint, and so the constraint is read: a copy per table, each dropped when the
    /// target declares nothing. A snapshot from before has the constraint in no derived table,
    /// which nothing here can say, and is refused with the way off it.
    /// </summary>
    [TestMethod]
    public void A_constraint_on_the_root_of_a_TPC_hierarchy_is_read_from_the_version_that_made_copies()
    {
        static void Hierarchy(ModelBuilder source, int? version)
        {
            if (version is { } stamped) source.HasAnnotation("CustomIndex:RenderingVersion", stamped);
            source.Entity<Vehicle>().UseTpcMappingStrategy().HasAnnotation(Annotation, """[{"parts":[{"path":"During","op":"&&"}]}]""");
            source.Entity<Car>();
            source.Entity<Truck>();
        }

        var drops = LegacyFixture.DiffFrom<MovedModels.SlotAlone>(source => Hierarchy(source, 3)).Shape().Where(sql => sql.Contains("DROP CONSTRAINT")).ToList();
        CollectionAssert.AreEquivalent(
            new[] { """ALTER TABLE "Car" DROP CONSTRAINT "EX_Car_During";""", """ALTER TABLE "Truck" DROP CONSTRAINT "EX_Truck_During";""" },
            drops);

        foreach (var version in new int?[] { null, 1, 2 })
        {
            var refused = Assert.ThrowsExactly<InvalidOperationException>(() => LegacyFixture.DiffFrom<MovedModels.SlotAlone>(source => Hierarchy(source, version)));
            StringAssert.Contains(refused.Message, "on Vehicle, a type of a TPC hierarchy with derived types, and was scaffolded before 5.5.0");
        }

        // A list without an entry holds no constraint and is nothing to refuse, in a snapshot of
        // any version (#171): neither it nor an empty annotation says a constraint exists.
        foreach (var empty in new[] { "[]", "" })
        {
            var operations = LegacyFixture.DiffFrom<MovedModels.SlotAlone>(source =>
            {
                source.Entity<Vehicle>().UseTpcMappingStrategy().HasAnnotation(Annotation, empty);
                source.Entity<Car>();
                source.Entity<Truck>();
            }).Shape();
            Assert.IsFalse(operations.Any(sql => sql.Contains("CONSTRAINT", StringComparison.Ordinal)), string.Join("\n", operations));
        }
    }

    // ── A member of a JSON document that 5.x wrote otherwise than a path resolves to here (#225) ──

    public sealed class Parcel
    {
        public int Id { get; set; }
        public NpgsqlTypes.NpgsqlRange<DateOnly> During { get; set; }
        public ParcelDetails Details { get; set; } = new();
    }

    public sealed class ParcelDetails
    {
        public string Label { get; set; } = "";
        public int Weight { get; set; }
        public byte[] Seal { get; set; } = [];
        public int[] Sizes { get; set; } = [];
    }

    private static void Parcels(ModelBuilder modelBuilder)
        => modelBuilder.Entity<Parcel>().ToTable("parcels").ComplexProperty(x => x.Details, details => details.ToJson("details"));

    private sealed class ParcelsAlone : ITestModel
    {
        public static void Build(ModelBuilder modelBuilder) => Parcels(modelBuilder);
    }

    private static List<string> OfParcels(string json, int? version = 3)
        => LegacyFixture.DiffFrom<ParcelsAlone>(source =>
        {
            Parcels(source);
            source.Entity<Parcel>().HasAnnotation(Annotation, json);
            if (version is { } rendering) source.HasAnnotation("CustomIndex:RenderingVersion", rendering);
        }).Shape();

    private static string Filtered(string filter)
        => $$"""[{"parts":[{"path":"During","op":"&&"}],"filter":"{{filter}}","name":"ex_parcel"}]""";

    /// <summary>
    /// 5.x compared a member's text in a filter, unless the member is one its current rendering
    /// casts. A string is text here too, and a number is the cast on both sides: those are read,
    /// and the snapshot's constraint is seen and dropped by a model that declares nothing. Binary
    /// data and a collection are another expression here, and read as they stand the handover
    /// would be empty over a constraint that says something else.
    /// </summary>
    [TestMethod]
    public void A_filter_over_a_member_5x_wrote_as_text_and_this_package_does_not_is_refused()
    {
        Assert.HasCount(1, OfParcels(Filtered("{Details.Label} <> ''")), "A string is its text on both sides.");
        Assert.HasCount(1, OfParcels(Filtered("{Details.Weight} > 0")), "A number is the cast on both sides.");
        Assert.HasCount(1, OfParcels(Filtered("{Id} > 0")), "A column is no member.");

        var binary = Assert.ThrowsExactly<InvalidOperationException>(() => OfParcels(Filtered("{Details.Seal} = 'AA=='")));
        StringAssert.Contains(binary.Message, "exclusion constraint of Parcel (ex_parcel)");
        StringAssert.Contains(binary.Message, "whose filter reads 'Details.Seal', binary data in a JSON document");

        var collection = Assert.ThrowsExactly<InvalidOperationException>(() => OfParcels(Filtered("{Details.Sizes} IS NOT NULL")));
        StringAssert.Contains(collection.Message, "whose filter reads 'Details.Sizes', a collection in a JSON document");
    }

    /// <summary>An element followed the snapshot's version, as an index's key did: before 5.4.0 a member was its text.</summary>
    [TestMethod]
    public void An_element_over_a_member_in_a_snapshot_from_before_5_4_is_refused()
    {
        const string OverAMember = """[{"parts":[{"path":"Details.Weight","op":"="},{"path":"During","op":"&&"}],"name":"ex_parcel"}]""";

        Assert.HasCount(1, OfParcels(OverAMember, version: 2));
        Assert.HasCount(1, OfParcels(OverAMember, version: 3));

        foreach (var version in new int?[] { null, 1 })
        {
            var refused = Assert.ThrowsExactly<InvalidOperationException>(() => OfParcels(OverAMember, version));
            StringAssert.Contains(refused.Message, "reads 'Details.Weight', a member of a JSON document, and was scaffolded before 5.4.0");
        }
    }
}
