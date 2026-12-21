using CodoMetis.EFCore.SchemaKit.PostgreSQL.Tests.Harness;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Metadata;
using Microsoft.EntityFrameworkCore.Migrations;

namespace CodoMetis.EFCore.SchemaKit.PostgreSQL.Tests;

/// <summary>
/// <c>SuppressExtensionCreation()</c> turns off every extension SchemaKit would create for a
/// declared object, and not <c>btree_gist</c> alone (#388). <c>btree_gist</c> is the one a
/// declaration of this package needs, so the second extension is <c>pg_trgm</c>, which an
/// object of a contributor written in the tests needs (<see cref="TrigramIndexContributor" />).
/// </summary>
[TestClass]
public sealed class ExtensionSuppressionTests
{
    private const string BtreeGist = "CREATE EXTENSION IF NOT EXISTS btree_gist;";

    private static List<string> Create<TModel>() where TModel : ITestModel
    {
        using var context = Contexts.Of<TModel>();
        return context.GetService<IMigrationsModelDiffer>().GetDifferences(null, context.Relational()).Shape();
    }

    /// <summary>The premise: the object of the other contributor gets its extension, ahead of everything, when nothing says otherwise.</summary>
    [TestMethod]
    public void An_object_that_needs_another_extension_gets_it_first()
        => CollectionAssert.AreEqual(
            new[] { ExtensionModels.CreateTrigram, "CreateTableOperation", ExtensionModels.CreateIndex },
            Create<ExtensionModels.Trigram>());

    [TestMethod]
    public void Suppressed_an_extension_other_than_btree_gist_is_not_created()
        => CollectionAssert.AreEqual(
            new[] { "CreateTableOperation", ExtensionModels.CreateIndex },
            Create<ExtensionModels.TrigramSuppressed>());

    /// <summary>Two objects, two extensions: both created without the switch, neither with it.</summary>
    [TestMethod]
    public void Suppressed_no_extension_is_created_whichever_object_needs_it()
    {
        var both = Create<ExtensionModels.TrigramAndScheduling>();
        CollectionAssert.Contains(both, BtreeGist);
        CollectionAssert.Contains(both, ExtensionModels.CreateTrigram);

        var suppressed = Create<ExtensionModels.TrigramAndSchedulingSuppressed>();
        Assert.IsFalse(suppressed.Any(o => o.Contains("EXTENSION", StringComparison.Ordinal)), string.Join("\n", suppressed));
        CollectionAssert.Contains(suppressed, ExtensionModels.CreateIndex);
    }

    /// <summary>The former name, kept for <c>preview.7</c>, is the same switch.</summary>
    [TestMethod]
    public void The_former_name_suppresses_every_extension_too()
        => CollectionAssert.AreEqual(
            Create<ExtensionModels.TrigramAndSchedulingSuppressed>(),
            Create<ExtensionModels.TrigramAndSchedulingSuppressedByTheFormerName>());

    /// <summary>Both names set 5.x's annotation, key and value, and nothing else on the model.</summary>
    [TestMethod]
    public void Both_names_set_the_annotation_5x_wrote()
    {
        foreach (var context in new DbContext[] { Contexts.Of<ExtensionModels.TrigramSuppressed>(), Contexts.Of<ExtensionModels.TrigramAndSchedulingSuppressedByTheFormerName>() })
        {
            using var _ = context;
            Assert.AreEqual(true, context.GetService<IDesignTimeModel>().Model.FindAnnotation("CustomTemporal:SuppressAutoExtension")?.Value);
        }
    }

    /// <summary>Declared with <c>HasPostgresExtension</c>, the other extension is Npgsql's to create, as <c>btree_gist</c> is.</summary>
    [TestMethod]
    public void An_extension_the_model_declares_is_Npgsqls_to_create()
        => CollectionAssert.AreEqual(
            new[] { "AlterDatabaseOperation", "CreateTableOperation", ExtensionModels.CreateIndex },
            Create<ExtensionModels.TrigramWithTheExtensionDeclared>());
}
