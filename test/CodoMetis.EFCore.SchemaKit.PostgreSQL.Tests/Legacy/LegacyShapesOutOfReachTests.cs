using CodoMetis.EFCore.SchemaKit.PostgreSQL.Tests.Harness;
using CodoMetis.EFCore.SchemaKit.Tests.Harness;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.EntityFrameworkCore.Migrations.Operations;
using NpgsqlTypes;

namespace CodoMetis.EFCore.SchemaKit.PostgreSQL.Tests.Legacy;

/// <summary>
/// What the published 5.6.0 let through and a declaration here is refused for, or was (#545): a
/// declaration on a type without a table, a condition on a member of a collection's element, and
/// a member whose type is in a schema or is a name in double quotes. The annotations and the
/// statements are the ones 5.6.0 wrote for this model, taken from its own generator.
/// </summary>
[TestClass]
public sealed class LegacyShapesOutOfReachTests
{
    public sealed class Shelf
    {
        public int Id { get; set; }
        public int A { get; set; }
        public NpgsqlRange<DateOnly> During { get; set; }
        public ShelfDoc Doc { get; set; } = new();
        public List<ShelfPage> Items { get; set; } = [];
    }

    public sealed class ShelfDoc
    {
        public int Rank { get; set; }
        public List<ShelfPage> Pages { get; set; } = [];
    }

    public sealed class ShelfPage
    {
        public int No { get; set; }
        public string Odd { get; set; } = "";
        public ShelfInner In { get; set; } = new();
    }

    public sealed class ShelfInner
    {
        public int Deep { get; set; }
    }

    private const string Indexes = "CustomIndex:CompositeIndexes";
    private const string Constraints = "CustomExclusion:Constraints";

    private static void Npgsql(DbContextOptionsBuilder<ModelOf> options) => options.UseNpgsql(Contexts.Offline, o => o.UseSchemaKit());

    internal static Action<ModelBuilder> Shelves(string? type = null, Action<EntityTypeBuilder<Shelf>>? more = null) => modelBuilder =>
    {
        modelBuilder.HasAnnotation("CustomIndex:RenderingVersion", 3);
        var entity = modelBuilder.Entity<Shelf>().ToTable("t");
        entity.ComplexProperty(x => x.Doc, d =>
        {
            d.ToJson();
            d.ComplexCollection(x => x.Pages, p => p.Property(x => x.Odd).HasJsonPropertyName("odd name"));
            if (type is not null) d.Property(x => x.Rank).HasColumnType(type);
        });
        entity.ComplexCollection(x => x.Items, i => i.ToJson("items"));
        more?.Invoke(entity);
    };

    /// <summary>A shape 5.6.0 built: the stated type of the member, the annotation, and the statement it wrote.</summary>
    internal sealed record Shape(string Name, string? Type, string Annotation, string Json, string Statement)
    {
        /// <summary>The model with the object in 5.x's format.</summary>
        public Action<ModelBuilder> Held => Shelves(Type, e => e.HasAnnotation(Annotation, Json));

        /// <summary>The model without it, which says that it may go (#479).</summary>
        public Action<ModelBuilder> Left => Shelves(Type, e => e.AcknowledgeLegacyDrop(Annotation == Constraints ? "ex" : "ix"));
    }

    private static Shape Filter(string filter, string written) => new($"a filter {filter}", null, Indexes,
        $$"""[{"paths":["A"],"unique":false,"filter":"{{filter}}","name":"ix"}]""", $"CREATE INDEX ix ON t (\"A\") WHERE {written};");

    private static Shape Typed(string type) => new($"a member of the type {type}", type, Indexes,
        """[{"paths":["Doc.Rank"],"unique":false,"name":"ix"}]""", $"CREATE INDEX ix ON t ((CAST(\"Doc\" ->> 'Rank' AS {type})));");

    internal static readonly Shape[] Shapes =
    [
        Filter("{Doc.Pages.No} IS NOT NULL", "(CAST(\"Doc\" #>> '{Pages,No}' AS integer)) IS NOT NULL"),
        // 5.6.0 had no blank behind the comma.
        Filter("{Doc.Pages.Odd} IS NULL", "(\"Doc\" #>> ARRAY['Pages', 'odd name']::text[]) IS NULL"),
        Filter("{Items.No} IS NOT NULL", "(CAST(items ->> 'No' AS integer)) IS NOT NULL"),
        Filter("{Doc.Pages.In.Deep} IS NOT NULL", "(CAST(\"Doc\" #>> '{Pages,In,Deep}' AS integer)) IS NOT NULL"),
        new("a constraint's filter {Doc.Pages.No}", null, Constraints, """[{"parts":[{"path":"During","op":"&&"}],"filter":"{Doc.Pages.No} IS NOT NULL","name":"ex"}]""",
            "ALTER TABLE t ADD CONSTRAINT ex EXCLUDE USING gist (\"During\" WITH &&) WHERE ((CAST(\"Doc\" #>> '{Pages,No}' AS integer)) IS NOT NULL);"),
        Typed("ext.rank"), Typed("ext.\"Dom\""), Typed("\"ext\".\"Dom\""), Typed("\"My Domain\""),
    ];

    public static IEnumerable<object[]> Built => Shapes.Select(shape => new object[] { shape.Name });

    /// <summary>What 5.6.0 built is dropped by the migration that leaves it, and its way back writes the statement 5.6.0 wrote.</summary>
    [TestMethod, DynamicData(nameof(Built))]
    public void What_5x_built_is_dropped_and_written_again_as_5x_wrote_it(string name)
    {
        var shape = Shapes.Single(shape => shape.Name == name);
        using var now = Leaving.Context(Npgsql, shape.Left);
        var answers = Leaving.Ask(now, Leaving.Written(Npgsql, shape.Held));

        foreach (var answer in answers) Assert.IsNull(answer.Refusal, $"{answer.Way}: {answer.Refusal}");
        CollectionAssert.AreEqual(new[] { shape.Annotation == Constraints ? "ALTER TABLE t DROP CONSTRAINT ex;" : "DROP INDEX ix;" }, Sql(answers[0]));
        CollectionAssert.AreEqual(new[] { shape.Statement }, Sql(answers[1]));
        Assert.IsEmpty(Sql(answers[2]));

        static List<string> Sql(Leaving.Answer answer) => [.. answer.Operations.OfType<SqlOperation>().Select(operation => operation.Sql)];
    }

    private const string OnA = """[{"paths":["A"],"unique":false,"name":"ix"}]""";

    /// <summary>
    /// 5.6.0 kept a declaration on a view and on a query in the snapshot and built nothing for it,
    /// so there is nothing to drop, nothing to create on the way back, and nothing to read. In the
    /// context's own model it is refused as on any other type: nothing here would act on it.
    /// </summary>
    [TestMethod]
    [DataRow(Indexes, OnA, false, DisplayName = "an index on a view")]
    [DataRow(Indexes, OnA, true, DisplayName = "an index on a query")]
    [DataRow(Constraints, """[{"parts":[{"path":"A","op":"="},{"path":"During","op":"&&"}],"name":"ex"}]""", false, DisplayName = "an exclusion constraint on a view")]
    [DataRow("CustomTemporal:Constraints", """[{"keys":["A"],"period":"During","name":"ak"}]""", false, DisplayName = "a temporal constraint on a view")]
    [DataRow("CustomIndex:IsIndexed", null, false, DisplayName = "an index on a property of a view")]
    public void What_5x_passed_over_on_a_type_without_a_table_is_passed_over(string annotation, string? json, bool query)
    {
        Action<ModelBuilder> Viewed(bool declared) => modelBuilder =>
        {
            modelBuilder.HasAnnotation("CustomIndex:RenderingVersion", 3);
            var entity = modelBuilder.Entity<Shelf>();
            entity.Ignore(x => x.Doc);
            entity.Ignore(x => x.Items);
            if (query) entity.ToSqlQuery("SELECT 1");
            else entity.ToView("shelves");
            if (!declared) return;
            if (json is not null) entity.HasAnnotation(annotation, json);
            else entity.Property(x => x.A).HasAnnotation(annotation, true);
        };

        using var now = Leaving.Context(Npgsql, Viewed(declared: false));
        var held = Leaving.Written(Npgsql, Viewed(declared: true));
        Assert.IsTrue(held.GetEntityTypes().Single().GetProperties().SelectMany(p => p.GetAnnotations()).Concat(held.GetEntityTypes().Single().GetAnnotations()).Any(a => a.Name == annotation), "the premise");

        foreach (var answer in Leaving.Ask(now, held))
        {
            Assert.IsNull(answer.Refusal, $"{answer.Way}: {answer.Refusal}");
            Assert.IsEmpty(answer.Operations, answer.Way);
        }

        using var own = Leaving.Context(Npgsql, Viewed(declared: true));
        var refused = Assert.ThrowsExactly<SchemaValidationException>(() => own.GetServiceOf<IMigrationsModelDiffer>().GetDifferences(null, Leaving.Own(own)));
        Assert.AreEqual("SK1009", refused.Diagnostics.Single().Id);
    }
}
