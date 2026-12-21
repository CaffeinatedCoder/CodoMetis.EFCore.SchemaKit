using CodoMetis.EFCore.SchemaKit.Tests.Harness;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Metadata;
using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.Extensions.DependencyInjection;

namespace CodoMetis.EFCore.SchemaKit.Tests.Migrations;

public static class ModelDeclarationModels
{
    public static readonly TestModelObject Touch = new TestModelObject.Function(["integer"], "text") { Schema = "audit", Name = "touch" };

    /// <summary>A model with one declaration of its own and nothing declared on an entity type.</summary>
    public sealed class OnTheModelAlone : IPlanModel
    {
        public static void Build(ModelBuilder modelBuilder)
        {
            modelBuilder.Entity<Thing>();
            modelBuilder.Model.Declare([Touch]);
        }
    }

    /// <summary>The same beside a declaration on an entity type.</summary>
    public sealed class BesideAnEntityTypes : IPlanModel
    {
        public static void Build(ModelBuilder modelBuilder)
        {
            modelBuilder.Entity<Thing>().Metadata.Declare([(TestGuard)new TestGuard.Trigger("Name") { Name = "tr_name" }]);
            modelBuilder.Model.Declare([Touch]);
        }
    }

    /// <summary>
    /// An annotation of the model under a name of a declaration's form, which no declaration API
    /// wrote: its owner has no contributor, and its value is no declaration.
    /// </summary>
    public sealed class NamedLikeADeclaration : IPlanModel
    {
        public const string Annotation = "CodoMetis:Elsewhere:Setting";

        public static void Build(ModelBuilder modelBuilder)
        {
            modelBuilder.Entity<Thing>();
            modelBuilder.Model.SetAnnotation(Annotation, "a setting of another package");
        }
    }

    /// <summary>The control: names that are near the form and not of it, and the form itself where nothing reads it, on a property.</summary>
    public sealed class NamedOtherwise : IPlanModel
    {
        public static void Build(ModelBuilder modelBuilder)
        {
            modelBuilder.Entity<Thing>().Property(x => x.Name).Metadata.SetAnnotation(NamedLikeADeclaration.Annotation, "a setting of another package");
            modelBuilder.Model.SetAnnotation("CodoMetis:Elsewhere", "two parts, as the stamp has");
            modelBuilder.Model.SetAnnotation("CodoMetis:Elsewhere:Setting:More", "four parts");
            modelBuilder.Model.SetAnnotation("CodoMetis:Elsewhere:", "no third part");
            modelBuilder.Model.SetAnnotation("Other:Elsewhere:Setting", "another prefix");
        }
    }

    /// <summary>The control: the entity type's declaration alone.</summary>
    public sealed class WithoutIt : IPlanModel
    {
        public static void Build(ModelBuilder modelBuilder)
            => modelBuilder.Entity<Thing>().Metadata.Declare([(TestGuard)new TestGuard.Trigger("Name") { Name = "tr_name" }]);
    }
}

/// <summary>
/// A declaration of the model's own is stored (#443) and nothing lands it yet (#445). Until
/// then a model that holds one is refused wherever a migration, <c>EnsureCreated()</c> or the
/// verifier would read it: passed over, its object would be left out without an error.
/// </summary>
[TestClass]
[DoNotParallelize]
public sealed class ModelDeclarationTests
{
    private const string Refusal = "creates nothing for it yet";

    private static Planned<TModel> Context<TModel>(Provider provider) where TModel : IPlanModel
        => SchemaOperationPlannerTests.Context<TModel>(provider, Model);

    private static void Model(IServiceCollection services) => services.AddSchemaContributor<TestModelObjectContributor>();

    private static IRelationalModel Own(DbContext context) => SchemaOperationPlannerTests.Model(context);

    private static void Refused(Action diff, string because)
    {
        var error = Assert.ThrowsExactly<InvalidOperationException>(diff, because);
        StringAssert.Contains(error.Message, Refusal, because);
        StringAssert.Contains(error.Message, "'Test.Model'", because);
        StringAssert.Contains(error.Message, "CodoMetis:Test.Model:", because);
    }

    [TestMethod]
    [DataRow(Provider.Npgsql), DataRow(Provider.SqlServer), DataRow(Provider.Sqlite)]
    public void A_model_that_holds_a_declaration_of_its_own_is_refused_on_either_side_of_a_diff(Provider provider)
    {
        using var alone = Context<ModelDeclarationModels.OnTheModelAlone>(provider);
        using var beside = Context<ModelDeclarationModels.BesideAnEntityTypes>(provider);
        using var without = Context<ModelDeclarationModels.WithoutIt>(provider);

        foreach (var context in new DbContext[] { alone, beside })
        {
            var differ = context.GetService<IMigrationsModelDiffer>();
            var name = context.GetType().GenericTypeArguments[0].Name;

            Refused(() => differ.GetDifferences(null, Own(context)), $"{name}, from nothing");
            Refused(() => differ.GetDifferences(Own(context), null), $"{name}, to nothing");
            Refused(() => differ.GetDifferences(Own(without), Own(context)), $"{name}, as the target");
            Refused(() => differ.GetDifferences(Own(context), Own(without)), $"{name}, as the source");
            Refused(() => differ.HasDifferences(null, Own(context)), $"{name}, asked whether it differs");
            Refused(() => differ.HasDifferences(Own(context), Own(context)), $"{name}, against itself");
        }

        // And it is the declaration of the model's that is refused: without it the same model is a migration.
        var control = without.GetService<IMigrationsModelDiffer>();
        Assert.AreEqual(1, control.GetDifferences(null, Own(without)).OfType<Microsoft.EntityFrameworkCore.Migrations.Operations.SqlOperation>().Count());
        Assert.IsFalse(control.HasDifferences(Own(without), Own(without)));
    }

    /// <summary>
    /// The name is reserved on the model, as it is on an entity type (decided 2026-12-21, #443):
    /// an annotation of the model named <c>CodoMetis:{X}:{Y}</c> is a declaration, whoever wrote
    /// it and whatever it holds. Counted only when its owner is registered or its value parses, a
    /// damaged declaration, and one whose owner's package was taken off the context, would be
    /// passed over without a word.
    /// </summary>
    [TestMethod]
    [DataRow(Provider.Npgsql), DataRow(Provider.SqlServer), DataRow(Provider.Sqlite)]
    public void An_annotation_of_the_model_named_like_a_declaration_is_one_whoever_wrote_it(Provider provider)
    {
        using var context = Context<ModelDeclarationModels.NamedLikeADeclaration>(provider);
        using var otherwise = Context<ModelDeclarationModels.NamedOtherwise>(provider);
        var differ = context.GetService<IMigrationsModelDiffer>();

        void IsRefused(Action diff, string because)
        {
            var error = Assert.ThrowsExactly<InvalidOperationException>(diff, because);
            StringAssert.Contains(error.Message, Refusal, because);
            StringAssert.Contains(error.Message, "a declaration of 'Elsewhere'", because);
            StringAssert.Contains(error.Message, $"'{ModelDeclarationModels.NamedLikeADeclaration.Annotation}'", because);
        }

        IsRefused(() => differ.GetDifferences(null, Own(context)), "from nothing");
        IsRefused(() => differ.GetDifferences(Own(context), null), "to nothing");
        IsRefused(() => differ.GetDifferences(Own(otherwise), Own(context)), "as the target");
        IsRefused(() => differ.GetDifferences(Own(context), Own(otherwise)), "as the source");
        IsRefused(() => differ.HasDifferences(Own(context), Own(context)), "against itself");

        // And it is the name's form that decides: two parts, four, an empty third, another prefix,
        // and the form itself on a property, where nothing reads it, are no declaration.
        var control = otherwise.GetService<IMigrationsModelDiffer>();
        Assert.AreEqual(0, control.GetDifferences(null, Own(otherwise)).OfType<Microsoft.EntityFrameworkCore.Migrations.Operations.SqlOperation>().Count());
        Assert.IsFalse(control.HasDifferences(Own(otherwise), Own(otherwise)));
    }

    /// <summary>What <c>migrations add</c> and <c>EnsureCreated()</c> run: the scaffolder, and the create script.</summary>
    [TestMethod]
    [DataRow(Provider.Npgsql), DataRow(Provider.SqlServer), DataRow(Provider.Sqlite)]
    public void No_migration_and_no_create_script_is_made_of_such_a_model(Provider provider)
    {
        using var context = Context<ModelDeclarationModels.OnTheModelAlone>(provider);

        Refused(() => Snapshots.Of(context), "migrations add");
        Refused(() => context.Database.GenerateCreateScript(), "the create script");
    }

    /// <summary>
    /// A snapshot that holds one is refused too, on a context that declares none: a later
    /// version wrote it, with an object in the database for it, and this one would plan the
    /// migration as if the object were not there.
    /// </summary>
    [TestMethod]
    [DataRow(Provider.Npgsql), DataRow(Provider.SqlServer), DataRow(Provider.Sqlite)]
    public void A_snapshot_that_holds_one_is_refused_on_either_side_too(Provider provider)
    {
        using var declaring = Context<ModelDeclarationModels.BesideAnEntityTypes>(provider);
        using var context = Context<ModelDeclarationModels.WithoutIt>(provider);
        var snapshot = context.GetService<IModelRuntimeInitializer>()
            .Initialize(Snapshots.Written(declaring).Model, designTime: true, validationLogger: null)
            .GetRelationalModel();
        var differ = context.GetService<IMigrationsModelDiffer>();

        Refused(() => differ.GetDifferences(snapshot, Own(context)), "as the source");
        Refused(() => differ.GetDifferences(Own(context), snapshot), "as the target");
        Refused(() => differ.HasDifferences(snapshot, Own(context)), "asked whether it differs");
    }

    /// <summary>The verifier reads the model through the planner's reading, and refuses it before a connection is opened.</summary>
    [TestMethod]
    [DataRow(Provider.Npgsql), DataRow(Provider.SqlServer), DataRow(Provider.Sqlite)]
    public async Task The_verifier_refuses_such_a_model_as_the_planner_does(Provider provider)
    {
        using var context = Context<ModelDeclarationModels.OnTheModelAlone>(provider);

        var error = await Assert.ThrowsExactlyAsync<InvalidOperationException>(() => context.Database.VerifySchemaKitAsync());

        StringAssert.Contains(error.Message, Refusal);
        Assert.AreEqual(System.Data.ConnectionState.Closed, context.Database.GetDbConnection().State);
    }
}
