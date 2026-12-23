using System.Linq.Expressions;
using CodoMetis.EFCore.SchemaKit.PostgreSQL.Tests.Harness;
using CodoMetis.EFCore.SchemaKit.PostgreSQL.Tests.Legacy;
using CodoMetis.EFCore.SchemaKit.Tests.Harness;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Metadata;
using Microsoft.EntityFrameworkCore.Migrations;

namespace CodoMetis.EFCore.SchemaKit.PostgreSQL.Tests;

/// <summary>
/// A declaration on the type that owns the table reads a column only a derived type has (#85,
/// decided by the maintainer on 2026-12-21): <c>((LodgingStay)x).GuestId</c>, stored as the path
/// <c>(Full.Name.Of.LodgingStay).GuestId</c>. The declaration stays on the base type, as #82
/// asks; the path says which derived type's property it is, since siblings may each have one of
/// the same name.
/// </summary>
[TestClass]
public sealed class DerivedTypePathTests
{
    private static IEntityType Entity<TModel>(DbContext context) => context.GetService<IDesignTimeModel>().Model.FindEntityType(typeof(Lodging))!;

    private static List<IAnnotation> Stored<TModel>() where TModel : ITestModel
    {
        using var context = Contexts.Of<TModel>();
        return [.. Entity<TModel>(context).GetAnnotations().Where(a => a.Name.StartsWith("CodoMetis:Pg.Index:", StringComparison.Ordinal))];
    }

    private static IRelationalModel Snapshot(DbContext context)
        => context.GetService<IModelRuntimeInitializer>().Initialize(Snapshots.Of(context).Model, designTime: true, validationLogger: null).GetRelationalModel();

    // ── What is stored ──

    /// <summary>
    /// The key and the value as a snapshot holds them, a named index and one without a name. A
    /// change that moves either is a change of the format: the path's form is permanent from the
    /// release that ships it.
    /// </summary>
    [TestMethod]
    public void A_path_that_names_a_derived_type_is_stored_as_this()
    {
        var stored = Stored<DerivedTypeModels.TwoIndexes>().ToDictionary(a => a.Name, a => (string)a.Value!);

        CollectionAssert.AreEquivalent(
            new Dictionary<string, string>
            {
                ["CodoMetis:Pg.Index:bdafe0ba66aa5054"] =
                    """{"$kind":"btree","v":3,"r":1,"name":"ix_stay_guest","keys":[{"column":"(CodoMetis.EFCore.SchemaKit.PostgreSQL.Tests.Harness.LodgingStay).GuestId","desc":false}],"include":[],"concurrently":false}""",
                ["CodoMetis:Pg.Index:6d70a7063a6d684d"] =
                    """{"$kind":"btree","v":3,"r":1,"keys":[{"column":"(CodoMetis.EFCore.SchemaKit.PostgreSQL.Tests.Harness.LodgingStay2).GuestId","desc":false}],"unique":{"nullsDistinct":true},"include":[],"concurrently":false}""",
            },
            stored);
    }

    /// <summary>The lambda and the record with the path as text are one declaration: the same keys and values.</summary>
    [TestMethod]
    public void The_lambda_stores_the_declaration_the_record_with_the_path_says()
    {
        var fromLambdas = Stored<DerivedTypeModels.TwoIndexes>().Select(a => (a.Name, a.Value)).ToList();
        var fromRecords = Stored<DerivedTypeModels.TwoIndexesAsRecords>().Select(a => (a.Name, a.Value)).ToList();

        CollectionAssert.AreEquivalent(fromLambdas, fromRecords);
    }

    // ── What it becomes ──

    /// <summary>
    /// Every kind of object over a derived type's property is created on the table's column for
    /// that type, a sibling's column of the same name apart, and the configured model and its
    /// snapshot resolve alike: a model against its own snapshot is no migration, both ways.
    /// </summary>
    [TestMethod]
    public void Each_object_reads_the_derived_types_column_on_the_model_and_on_its_snapshot()
    {
        using var context = Contexts.Of<DerivedTypeModels.Declared>();
        var differ = context.GetService<IMigrationsModelDiffer>();
        var snapshot = Snapshot(context);

        string[] created =
        [
            "CREATE EXTENSION IF NOT EXISTS btree_gist;",
            """CREATE INDEX ix_hold ON lodgings ("RoomId") WHERE ("GuestId" <> 5 OR "GuestId" IS NULL);""",
            """CREATE INDEX ix_floor ON lodgings ("Floor");""",
            """CREATE UNIQUE INDEX "IX_lodgings_LodgingStay2_GuestId" ON lodgings ("LodgingStay2_GuestId");""",
            """CREATE INDEX ix_nights ON lodgings ("RoomId") WHERE "Nights" > 2;""",
            """CREATE INDEX ix_city ON lodgings ("Home_City");""",
            """CREATE INDEX ix_stay_guest ON lodgings ("LodgingStay_GuestId");""",
            """ALTER TABLE lodgings ADD CONSTRAINT ex_stay EXCLUDE USING gist ("LodgingStay_GuestId" WITH =, "Period" WITH &&);""",
        ];

        CollectionAssert.AreEqual(created, differ.GetDifferences(null, context.Relational()).Sql(), "the configured model");
        CollectionAssert.AreEqual(created, differ.GetDifferences(null, snapshot).Sql(), "its snapshot");
        Assert.AreEqual(0, differ.GetDifferences(snapshot, context.Relational()).Count, "up");
        Assert.AreEqual(0, differ.GetDifferences(context.Relational(), snapshot).Count, "down");
    }

    /// <summary>
    /// The column is NULL in the rows of every other type of the table, whatever the property
    /// says: a comparison is written with EF Core's null test, as its query for the same lambda
    /// is, on the model and on its snapshot.
    /// </summary>
    [TestMethod]
    public void A_condition_on_a_derived_types_property_is_the_condition_EF_Cores_query_writes()
    {
        using var context = Contexts.Of<DerivedTypeModels.Declared>();
        var differ = context.GetService<IMigrationsModelDiffer>();

        string Queried(Expression<Func<Lodging, bool>> condition)
        {
            var query = context.Set<Lodging>().Where(condition).Select(x => x.Id).ToQueryString();
            return query[(query.IndexOf("WHERE ", StringComparison.Ordinal) + "WHERE ".Length)..].Trim().Replace("l.", "");
        }

        string Condition(IRelationalModel model, string index)
        {
            var statement = differ.GetDifferences(null, model).Sql().Single(sql => sql.Contains($" {index} ON ", StringComparison.Ordinal));
            return statement[(statement.IndexOf("WHERE ", StringComparison.Ordinal) + "WHERE ".Length)..].TrimEnd(';');
        }

        foreach (var model in new[] { context.Relational(), Snapshot(context) })
        {
            Assert.AreEqual($"({Queried(x => ((LodgingHold)x).GuestId != 5)})", Condition(model, "ix_hold"));
            Assert.AreEqual(Queried(x => (x as LodgingStay)!.Nights > 2), Condition(model, "ix_nights"));
        }
    }

    // ── Coming from 5.x ──

    private sealed class OnTheBaseType : ITestModel
    {
        public static void Build(ModelBuilder modelBuilder) => DerivedTypeModels.Lodgings(modelBuilder).DeclarePostgres(pg =>
        [
            pg.BTree(x => ((LodgingStay)x).GuestId, name: "ix_stay_guest"),
            pg.Unique(x => ((LodgingStay2)x).GuestId),
            pg.Exclusion(pg.Equal(x => ((LodgingStay)x).GuestId).Overlaps(x => x.Period), name: "ex_stay"),
        ]);
    }

    /// <summary>
    /// 5.x took an index and an exclusion constraint declared on the derived type, and stored it there. Its snapshot is read
    /// as it is (#82 refuses such a declaration in the context's own model alone), and is the
    /// objects the model declares on the base type with the derived type in the path: the same
    /// columns and the same names, the default one included, so the first migration after the
    /// move is empty, both ways.
    /// </summary>
    [TestMethod]
    public void A_5x_snapshot_with_the_objects_on_the_derived_type_is_the_model_on_the_base_type_both_ways()
    {
        using var context = LegacyFixture.Context<OnTheBaseType>();
        var builder = new ModelBuilder(context.GetService<Microsoft.EntityFrameworkCore.Metadata.Conventions.Infrastructure.IConventionSetBuilder>().CreateConventionSet());
        DerivedTypeModels.Lodgings(builder);
        builder.HasAnnotation("CustomIndex:RenderingVersion", 3);
        builder.Entity<LodgingStay>().HasAnnotation("CustomIndex:CompositeIndexes", """[{"paths":["GuestId"],"unique":false,"name":"ix_stay_guest"}]""");
        builder.Entity<LodgingStay2>().HasAnnotation("CustomIndex:CompositeIndexes", """[{"paths":["GuestId"],"unique":true}]""");
        builder.Entity<LodgingStay>().HasAnnotation(
            "CustomExclusion:Constraints", """[{"parts":[{"path":"GuestId","op":"="},{"path":"Period","op":"\u0026\u0026"}],"name":"ex_stay"}]""");
        var finalized = builder.FinalizeModel();
        var legacy = LegacyFixture.Prepare(context, finalized);
        var differ = context.GetService<IMigrationsModelDiffer>();

        Assert.AreEqual(0, differ.GetDifferences(legacy, context.Relational()).Count, "up");
        Assert.AreEqual(0, differ.GetDifferences(context.Relational(), legacy).Count, "down");

        // The control: what the 5.x snapshot holds, against a model that declares nothing.
        using var bare = LegacyFixture.Confirmed<DerivedTypeModels.Bare>(now => LegacyFixture.Prepare(now, finalized));
        CollectionAssert.AreEquivalent(
            new[] { "DROP INDEX ix_stay_guest;", """DROP INDEX "IX_lodgings_LodgingStay2_GuestId";""", "ALTER TABLE lodgings DROP CONSTRAINT ex_stay;" },
            bare.GetService<IMigrationsModelDiffer>().GetDifferences(LegacyFixture.Prepare(bare, finalized), bare.Relational()).Sql());
    }
}
