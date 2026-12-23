using CodoMetis.EFCore.SchemaKit.PostgreSQL.Tests.Legacy;
using CodoMetis.EFCore.SchemaKit.Tests.Harness;
using CodoMetis.EFCore.SchemaKit.Tests.Integration;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.EntityFrameworkCore.Migrations.Operations;

namespace CodoMetis.EFCore.SchemaKit.PostgreSQL.Tests.Integration;

/// <summary>
/// The statements the published 5.6.0 wrote for the shapes of <see cref="LegacyShapesOutOfReachTests" />
/// (#545): PostgreSQL takes each, so a database holds the object, and the first migration drops it
/// and its way back leaves what there was.
/// </summary>
[TestClass]
[TestCategory("Integration")]
[DoNotParallelize]
public sealed class LegacyShapesOutOfReachLiveTests
{
    public static IEnumerable<object[]> Built => LegacyShapesOutOfReachTests.Built;

    [TestMethod, DynamicData(nameof(Built))]
    public void The_object_5x_built_is_left_and_gone_back_to(string name)
    {
        var shape = LegacyShapesOutOfReachTests.Shapes.Single(shape => shape.Name == name);
        using LiveDatabase database = new();
        void Npgsql(DbContextOptionsBuilder<ModelOf> options) => options.UseNpgsql(database.ConnectionString, o => o.UseSchemaKit());

        using var now = Leaving.Context(Npgsql, LegacyShapesOutOfReachTests.Shelves(shape.Type));
        now.Database.EnsureCreated();
        database.Execute("CREATE SCHEMA ext; CREATE DOMAIN ext.rank AS integer; CREATE DOMAIN ext.\"Dom\" AS integer; CREATE DOMAIN \"My Domain\" AS integer;");
        var bare = Objects(database);

        database.Execute(shape.Statement);
        var built = Objects(database);
        Assert.HasCount(bare.Count + 1, built);

        var answers = Leaving.Ask(now, Leaving.Written(Npgsql, LegacyShapesOutOfReachTests.Shelves(shape.Type, e => e.HasAnnotation(shape.Annotation, shape.Json))));
        foreach (var answer in answers) Assert.IsNull(answer.Refusal, $"{answer.Way}: {answer.Refusal}");
        Run(answers[0].Operations);
        CollectionAssert.AreEqual(bare, Objects(database));
        Run(answers[1].Operations);
        CollectionAssert.AreEqual(built, Objects(database));

        void Run(IReadOnlyList<MigrationOperation> operations)
        {
            foreach (var command in now.GetServiceOf<IMigrationsSqlGenerator>().Generate(operations, null)) database.Execute(command.CommandText);
        }
    }

    private static List<string> Objects(LiveDatabase database) => database.Indexes();
}
