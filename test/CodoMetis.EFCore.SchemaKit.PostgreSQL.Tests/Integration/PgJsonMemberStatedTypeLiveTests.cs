using CodoMetis.EFCore.SchemaKit.Tests.Harness;
using CodoMetis.EFCore.SchemaKit.Tests.Integration;
using Microsoft.EntityFrameworkCore;

namespace CodoMetis.EFCore.SchemaKit.PostgreSQL.Tests.Integration;

/// <summary>
/// The pairs of <see cref="PgJsonMemberStatedTypeTests" /> on a server (#553): it takes the index,
/// the verifier finds it as declared, and the planner takes it for the query EF Core writes.
/// </summary>
[TestClass]
[TestCategory("Integration")]
[DoNotParallelize]
public sealed class PgJsonMemberStatedTypeLiveTests
{
    public static IEnumerable<object[]> Taken => PgJsonMemberStatedTypeTests.Taken;

    [TestMethod, DynamicData(nameof(Taken))]
    public async Task The_planner_takes_the_index_for_the_query_EF_Core_writes(string name, string type)
    {
        var pair = PgJsonMemberStatedTypeTests.Of(name, type);
        using var database = new LiveDatabase();
        using var context = Leaving.Context(options => options.UseNpgsql(database.ConnectionString, o => o.UseSchemaKit()), pair.Declared);
        context.Database.EnsureCreated();

        var report = await context.Database.VerifySchemaKitAsync();
        Assert.IsTrue(report.IsClean, report.ToString());

        var query = pair.Query(context).ToQueryString();
        using var connection = database.Open();
        connection.Execute("SET enable_seqscan = off");
        StringAssert.Contains(string.Join("\n", connection.Column("EXPLAIN " + query)), " ix ", query);
    }
}
