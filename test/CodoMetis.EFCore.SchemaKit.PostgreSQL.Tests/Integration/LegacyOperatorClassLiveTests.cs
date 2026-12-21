using CodoMetis.EFCore.SchemaKit.PostgreSQL.Tests.Harness;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.EntityFrameworkCore.Migrations.Operations;

namespace CodoMetis.EFCore.SchemaKit.PostgreSQL.Tests.Integration;

/// <summary>
/// An operator class in another schema of an index 5.x scaffolded, on a live server (#471): the
/// index built by the statement 5.x's migration is applied with, and the one built from what the
/// reader makes of the same index, are one index in the catalog, and the verifier calls the first
/// <c>Present</c> against the declaration. <c>ComplexIndexes5xOperatorClassTests</c> holds that the
/// reader makes that declaration of the snapshot, with no operations both ways.
/// </summary>
[TestClass]
[TestCategory("Integration")]
[DoNotParallelize]
public sealed class LegacyOperatorClassLiveTests
{
    /// <summary>
    /// Applies the operation 5.x scaffolded, through the generator of a context wired with
    /// SchemaKit, as a migration of 5.x is applied after the move; then compares the index with the
    /// one <c>EnsureCreated()</c> builds for <typeparamref name="TModel" />, and verifies it.
    /// </summary>
    private static void BuiltAlike<TModel>(CreateIndexOperation scaffolded, string named) where TModel : ITestModel
    {
        List<string> expected;
        using (var created = new LiveDatabase())
        {
            using var context = Contexts.Of<TModel>(created.ConnectionString);
            context.Database.EnsureCreated();
            expected = created.Indexes();
        }

        Assert.AreEqual(1, expected.Count, string.Join("\n", expected));
        StringAssert.Contains(expected[0], named);

        using var database = new LiveDatabase();
        database.Create<QualifiedModels.InTheirSchema>();
        using (var context = Contexts.Of<QualifiedModels.InTheirSchema>(database.ConnectionString))
        {
            foreach (var command in context.GetService<IMigrationsSqlGenerator>().Generate([scaffolded], model: null))
                database.Execute(command.CommandText);
        }

        CollectionAssert.AreEqual(expected, database.Indexes());

        using var verifying = Contexts.Of<TModel>(database.ConnectionString);
        var report = verifying.Database.VerifySchemaKitAsync().GetAwaiter().GetResult();
        Assert.IsTrue(report.IsClean, string.Join("\n", report.NotPresent));
        Assert.IsInstanceOfType<CatalogFinding.Present>(report.Objects.Single().Finding);
    }

    /// <summary>
    /// An index on an expression, which 5.x's own generator wrote with the class as it was, in
    /// capitals: the server folded both words, and found the class in <c>extensions</c>.
    /// </summary>
    [TestMethod]
    public void A_class_5x_wrote_in_capitals_with_its_schema_is_the_declared_one()
    {
        var scaffolded = new CreateIndexOperation
        {
            Name = QualifiedModels.Trigram,
            Table = "role_grants",
            Columns = ["lower(\"Note\")", "__requires_UseNpgsqlComplexIndexes__"],
        };
        scaffolded.AddAnnotation("CustomIndex:IndexParts", """[{"e":true,"v":"lower(\"Note\")"}]""");
        scaffolded.AddAnnotation("Npgsql:IndexMethod", "gin");
        scaffolded.AddAnnotation("Npgsql:IndexOperators", new[] { "EXTENSIONS.Gin_Trgm_Ops" });

        BuiltAlike<QualifiedModels.LowerTrigramInItsSchema>(scaffolded, "extensions.gin_trgm_ops");
    }

    /// <summary>An index on a column, which Npgsql's generator wrote: parted at the dot, each part delimited.</summary>
    [TestMethod]
    public void A_class_Npgsql_wrote_with_its_schema_is_the_declared_one()
    {
        var scaffolded = new CreateIndexOperation { Name = QualifiedModels.Trigram, Table = "role_grants", Columns = ["Note"] };
        scaffolded.AddAnnotation("Npgsql:IndexMethod", "gin");
        scaffolded.AddAnnotation("Npgsql:IndexOperators", new[] { "extensions.gin_trgm_ops" });

        BuiltAlike<QualifiedModels.TrigramInItsSchema>(scaffolded, "extensions.gin_trgm_ops");
    }
}
