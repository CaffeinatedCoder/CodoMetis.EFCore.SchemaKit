using System.Text.RegularExpressions;
using CodoMetis.EFCore.SchemaKit.Declarations.Internal;
using CodoMetis.EFCore.SchemaKit.Resolution.Internal;
using CodoMetis.EFCore.SchemaKit.Tests.Harness;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Metadata;
using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.Extensions.DependencyInjection;

namespace CodoMetis.EFCore.SchemaKit.Tests.Migrations;

/// <summary>A declaration of the model's whose owner is <see cref="TestGuard" />'s, whose contributor resolves in a table.</summary>
public sealed record TableOwnedModelObject(string Body) : ISchemaDeclaration<TableOwnedModelObject>, IModelSchemaObject
{
    public static string OwnerId => TestGuard.OwnerId;

    public string Owner => OwnerId;

    public string Kind => "function";

    public string? Schema { get; init; }

    public string? Name { get; init; }

    public ValueList<string>? Signature { get; init; } = [];

    public int Epoch { get; init; } = 1;

    public void Write(SchemaJsonWriter writer) => writer.String("body", Body);

    public static TableOwnedModelObject Read(SchemaDeclarationHeader header, SchemaJsonReader reader)
        => new(reader.String("body")) { Schema = header.Schema, Name = header.Name, Signature = header.Signature, Epoch = header.Epoch };
}

/// <summary>A declaration of an entity type's whose owner is <see cref="TestModelObject" />'s, whose contributor is the model's.</summary>
public sealed record ModelOwnedTableObject(string Column) : ISchemaDeclaration<ModelOwnedTableObject>
{
    public static string OwnerId => TestModelObject.OwnerId;

    public string Owner => OwnerId;

    public string Kind => "trigger";

    public string? Name { get; init; }

    public int Epoch { get; init; } = 1;

    public void Write(SchemaJsonWriter writer) => writer.String("column", Column);

    public static ModelOwnedTableObject Read(SchemaDeclarationHeader header, SchemaJsonReader reader)
        => new(reader.String("column")) { Name = header.Name, Epoch = header.Epoch };
}

/// <summary>A descriptor in a table, which a contributor of the model's may not answer.</summary>
public sealed record TableScopedDescriptor(TableRef Table, QualifiedName Name) : ISchemaDescriptor
{
    public SchemaScope Scope => new SchemaScope.Table(Table);

    public ValueList<Dependency> Dependencies => [];

    public ISchemaDescriptor WithName(QualifiedName name) => this with { Name = name };
}

/// <summary>A contributor of the model's, written against the public contract alone, that answers an object in a table.</summary>
public sealed class TableScopedModelContributor(SchemaContributorDependencies dependencies)
    : ModelSchemaContributor<TestModelObject, TableScopedDescriptor>(dependencies)
{
    public override SchemaPlacement Placement => SchemaPlacement.AfterTables(order: 1);

    protected override TableScopedDescriptor Resolve(TestModelObject declaration, SchemaResolver resolver)
        => new(new TableRef(null, resolver.Dialect.Identifier("Things")), new QualifiedName(null, resolver.Dialect.Identifier(declaration.Name!)));

    protected override void Create(TableScopedDescriptor descriptor, SchemaSql sql) => throw new NotSupportedException();
    protected override void Drop(TableScopedDescriptor descriptor, SchemaSql sql) => throw new NotSupportedException();
    protected override SchemaChange Plan(TableScopedDescriptor from, TableScopedDescriptor to, SchemaSql sql) => throw new NotSupportedException();
    protected override Impact ImpactOf(TableScopedDescriptor descriptor, BaseChange change) => throw new NotSupportedException();
    protected override IEnumerable<SchemaDiagnostic> Check(SchemaCheck<TestModelObject, TableScopedDescriptor> model) => [];
    protected override IEnumerable<NameClaim> Claims(TableScopedDescriptor descriptor) => [];
}

public static class DeclarationPlaceModels
{
    public static readonly TestModelObject Touch = ModelDeclarationModels.Touch;

    public static readonly TestModelObject German = new TestModelObject.Collation("de-u-co-phonebk") { Name = "german" };

    public static readonly TestGuard Trigger = new TestGuard.Trigger("Name") { Name = "tr_name" };

    public sealed class NoDefaultSchema : IPlanModel
    {
        public static void Build(ModelBuilder modelBuilder) => modelBuilder.Entity<Thing>();
    }

    public sealed class AppDefaultSchema : IPlanModel
    {
        public static void Build(ModelBuilder modelBuilder)
        {
            modelBuilder.HasDefaultSchema("app");
            modelBuilder.Entity<Thing>();
        }
    }

    /// <summary>Each owner where its contributor takes it: the control of the two below.</summary>
    public sealed class EachInItsPlace : IPlanModel
    {
        public static void Build(ModelBuilder modelBuilder)
        {
            modelBuilder.Entity<Thing>().Metadata.Declare([Trigger]);
            modelBuilder.Model.Declare([Touch]);
        }
    }

    /// <summary>An owner whose contributor resolves in a table, declared on the model.</summary>
    public sealed class TableOwnerOnTheModel : IPlanModel
    {
        public static void Build(ModelBuilder modelBuilder)
        {
            modelBuilder.Entity<Thing>();
            modelBuilder.Model.Declare([new TableOwnedModelObject("SELECT 1") { Schema = "audit", Name = "touch" }]);
        }
    }

    /// <summary>An owner whose contributor is the model's, declared on an entity type.</summary>
    public sealed class ModelOwnerOnAnEntityType : IPlanModel
    {
        public static void Build(ModelBuilder modelBuilder)
            => modelBuilder.Entity<Thing>().Metadata.Declare([new ModelOwnedTableObject("Name") { Name = "tr_name" }]);
    }
}

/// <summary>
/// Where a declaration belongs is its contributor's to say (#444): a
/// <see cref="SchemaContributor{TDeclaration, TDescriptor}" /> resolves an entity type's
/// declarations in a table, a <see cref="ModelSchemaContributor{TDeclaration, TDescriptor}" />
/// resolves the model's with a resolver that has none. Each refuses the other place, where a
/// declaration is written and where a snapshot holds one.
/// </summary>
[TestClass]
[DoNotParallelize]
public sealed class DeclarationPlaceTests
{
    private static Planned<TModel> Context<TModel>(Provider provider = Provider.Npgsql) where TModel : IPlanModel
        => SchemaOperationPlannerTests.Context<TModel>(provider, Model);

    private static void Model(IServiceCollection services) => services.AddSchemaContributor<TestModelObjectContributor>();

    /// <summary>A context wired through the provider's SchemaKit package, whose dialect knows the provider's default schema.</summary>
    private static Planned<TModel> Packaged<TModel>(Provider provider) where TModel : IPlanModel
    {
        var builder = new DbContextOptionsBuilder<Planned<TModel>>();
        builder.ConfigureWarnings(w => w.Ignore(Microsoft.EntityFrameworkCore.Diagnostics.CoreEventId.ManyServiceProvidersCreatedWarning));
        _ = provider switch
        {
            Provider.Npgsql    => builder.UseNpgsql("Host=localhost;Database=schemakit_tests", o => PostgreSQL.SchemaKitNpgsqlDbContextOptionsBuilderExtensions.UseSchemaKit(o)),
            Provider.SqlServer => builder.UseSqlServer("Server=localhost;Database=schemakit_tests;TrustServerCertificate=true", o => SqlServer.SchemaKitSqlServerDbContextOptionsBuilderExtensions.UseSchemaKit(o)),
            _                  => throw new ArgumentOutOfRangeException(nameof(provider)),
        };
        ServicesExtension.Add(builder, "model", Model);
        return new Planned<TModel>(builder.Options);
    }

    private static T Contributor<T>(DbContext context) => context.GetService<IEnumerable<ISchemaContributor>>().OfType<T>().Single();

    private static IRelationalModel Own(DbContext context) => SchemaOperationPlannerTests.Model(context);

    // ---- the resolver without a table ---------------------------------------------------------------

    /// <summary>
    /// The resolver a declaration of the model is handed has the dialect and the schema an object
    /// without one is in, and no table: the model's default schema, failing that the dialect's,
    /// and from a snapshot what it is from the model. The contributor is the sample contract's,
    /// written against the public contract alone.
    /// </summary>
    /// <remarks>
    /// The kernel's own dialect knows no default schema, so a row wired through a provider's
    /// package is what shows the dialect's: PostgreSQL's <c>public</c> and SQL Server's <c>dbo</c>.
    /// </remarks>
    [TestMethod]
    [DataRow(Provider.Npgsql, false, false, null), DataRow(Provider.SqlServer, false, false, null), DataRow(Provider.Sqlite, false, false, null)]
    [DataRow(Provider.Npgsql, true, false, "public"), DataRow(Provider.SqlServer, true, false, "dbo")]
    [DataRow(Provider.Npgsql, false, true, "app"), DataRow(Provider.SqlServer, false, true, "app"), DataRow(Provider.Sqlite, false, true, "app")]
    [DataRow(Provider.Npgsql, true, true, "app"), DataRow(Provider.SqlServer, true, true, "app")]
    public void A_contributor_of_the_model_is_handed_a_resolver_without_a_table(Provider provider, bool package, bool modelDefault, string? schema)
    {
        using var context = (package, modelDefault) switch
        {
            (false, false) => (DbContext)Context<DeclarationPlaceModels.NoDefaultSchema>(provider),
            (false, true)  => Context<DeclarationPlaceModels.AppDefaultSchema>(provider),
            (true, false)  => Packaged<DeclarationPlaceModels.NoDefaultSchema>(provider),
            (true, true)   => Packaged<DeclarationPlaceModels.AppDefaultSchema>(provider),
        };
        var factory = context.GetService<SchemaResolverFactory>();
        var contributor = (ISchemaContributor)Contributor<TestModelObjectContributor>(context);
        var model = context.GetService<IDesignTimeModel>().Model;
        var snapshot = context.GetService<IModelRuntimeInitializer>()
            .Initialize(Snapshots.Written(context).Model, designTime: true, validationLogger: null);

        foreach (var (side, sideModel) in new[] { ("model", (IReadOnlyModel)model), ("snapshot", snapshot) })
        {
            var resolver = factory.Create(sideModel, DeclarationPlaceModels.German);
            Assert.IsNotInstanceOfType<TableResolver>(resolver, side);
            Assert.AreEqual(schema, resolver.DefaultSchema?.Name, side);

            var unqualified = (TestModelObjectDescriptor)contributor.Resolve(DeclarationPlaceModels.German, resolver);
            Assert.AreEqual(schema, unqualified.Name.Schema?.Name, $"{side}: an object without a schema is in the default one");
            Assert.AreEqual("german", unqualified.Name.Name.Name, side);

            var qualified = (TestModelObjectDescriptor)contributor.Resolve(DeclarationPlaceModels.Touch, resolver);
            Assert.AreEqual("audit.touch", $"{qualified.Name.Schema!.Name}.{qualified.Name.Name.Name}", side);
            CollectionAssert.AreEqual(new[] { "integer" }, qualified.Signature!.ToArray(), side);
        }

        // A declaration that names the default schema is the same object as one that names none.
        var named = (ISchemaDescriptor)contributor.Resolve(DeclarationPlaceModels.German with { Schema = schema }, factory.Create(model, DeclarationPlaceModels.German));
        Assert.AreEqual(contributor.Resolve(DeclarationPlaceModels.German, factory.Create(model, DeclarationPlaceModels.German)), named);
    }

    /// <summary>An epoch this version does not know is refused for the model as for an entity type.</summary>
    [TestMethod]
    public void A_declaration_of_the_model_of_an_unknown_epoch_gets_no_resolver()
    {
        using var context = Context<DeclarationPlaceModels.NoDefaultSchema>();
        var factory = context.GetService<SchemaResolverFactory>();

        var error = Assert.ThrowsExactly<InvalidOperationException>(
            () => factory.Create(context.GetService<IDesignTimeModel>().Model, DeclarationPlaceModels.German with { Epoch = 2 }));

        StringAssert.Contains(error.Message, "on the model was written under the resolution epoch 2");
    }

    /// <summary>A contributor of the model's answers an object of a schema or of the database, and never one of a table.</summary>
    [TestMethod]
    public void A_contributor_of_the_model_that_answers_an_object_in_a_table_is_refused()
    {
        using var context = Context<DeclarationPlaceModels.NoDefaultSchema>();
        var resolver = context.GetService<SchemaResolverFactory>().Create(context.GetService<IDesignTimeModel>().Model, DeclarationPlaceModels.Touch);
        var contributor = (ISchemaContributor)new TableScopedModelContributor(new SchemaContributorDependencies());

        var error = Assert.ThrowsExactly<InvalidOperationException>(() => contributor.Resolve(DeclarationPlaceModels.Touch, resolver));

        StringAssert.Contains(error.Message, "TableScopedModelContributor'.Resolve answered 'touch' in a table");
        StringAssert.Contains(error.Message, "derives from ModelSchemaContributor");
    }

    /// <summary>A contributor of a table's objects is never handed a resolver without a table.</summary>
    [TestMethod]
    public void A_contributor_of_a_tables_objects_handed_a_resolver_without_a_table_refuses_it()
    {
        using var context = Context<DeclarationPlaceModels.NoDefaultSchema>();
        var resolver = context.GetService<SchemaResolverFactory>().Create(context.GetService<IDesignTimeModel>().Model, DeclarationPlaceModels.Trigger);
        var contributor = (ISchemaContributor)Contributor<TestGuardContributor>(context);

        var error = Assert.ThrowsExactly<InvalidOperationException>(() => contributor.Resolve(DeclarationPlaceModels.Trigger, resolver));

        StringAssert.Contains(error.Message, "resolves the objects of 'Test.Guard' in a table, and was handed a resolver without one");
    }

    // ---- where a declaration is written -------------------------------------------------------------

    /// <summary>
    /// The registration says where an owner's declarations belong, and <c>Declare</c> asks it. The
    /// declaration's type and the contributor's are two types, which may share an owner: a
    /// declaration of the model whose owner's contributor resolves in a table, and one of an
    /// entity type whose owner's contributor is the model's.
    /// </summary>
    [TestMethod]
    [DataRow(Provider.Npgsql), DataRow(Provider.SqlServer), DataRow(Provider.Sqlite)]
    public void An_owner_declared_where_its_contributor_does_not_resolve_is_refused_where_it_is_written(Provider provider)
    {
        using var onTheModel = Context<DeclarationPlaceModels.TableOwnerOnTheModel>(provider);
        using var onAnEntityType = Context<DeclarationPlaceModels.ModelOwnerOnAnEntityType>(provider);
        using var control = Context<DeclarationPlaceModels.EachInItsPlace>(provider);

        var model = Assert.ThrowsExactly<InvalidOperationException>(() => onTheModel.Model, "on the model");
        StringAssert.StartsWith(model.Message, "The model declares a 'Test.Guard' object (TableOwnedModelObject)");
        StringAssert.Contains(model.Message, "derives from SchemaContributor: it resolves its objects in a table");

        var entityType = Assert.ThrowsExactly<InvalidOperationException>(() => onAnEntityType.Model, "on an entity type");
        StringAssert.StartsWith(entityType.Message, "Thing declares a 'Test.Model' object (ModelOwnedTableObject)");
        StringAssert.Contains(entityType.Message, "derives from ModelSchemaContributor");

        // Each owner in the place its contributor takes it is stored.
        var stored = control.GetService<IDesignTimeModel>().Model;
        Assert.AreEqual(1, stored.GetDeclarations<TestModelObject>().Count);
        Assert.AreEqual(1, stored.FindEntityType(typeof(Thing))!.GetDeclarations<TestGuard>().Count);
    }

    // ---- where a snapshot holds a declaration ------------------------------------------------------

    /// <summary>
    /// A snapshot whose annotation is in the place its contributor does not resolve: only a hand
    /// edit makes one, since <c>Declare</c> refuses it. Read from an entity type, a declaration of
    /// the model would be handed the entity type's table and created once in it, so it is refused
    /// before anything resolves it, on either side of a diff.
    /// </summary>
    [TestMethod]
    [DataRow(Provider.Npgsql), DataRow(Provider.SqlServer), DataRow(Provider.Sqlite)]
    public void A_snapshot_with_a_declaration_of_the_model_on_an_entity_type_is_refused_and_not_resolved(Provider provider)
    {
        using var context = Context<DeclarationPlaceModels.NoDefaultSchema>(provider);
        var code = Snapshots.Written(context).Code;
        var snapshot = Initialized(context, OnTheEntityType(code, DeclarationPlaceModels.Touch));
        var differ = context.GetService<IMigrationsModelDiffer>();
        var contributor = Contributor<TestModelObjectContributor>(context);

        void IsRefused(Action diff, string because)
        {
            var error = Assert.ThrowsExactly<InvalidOperationException>(diff, because);
            StringAssert.StartsWith(error.Message, "Thing carries a declaration of 'Test.Model', and the contributor of 'Test.Model' derives from ModelSchemaContributor", because);
        }

        IsRefused(() => differ.GetDifferences(snapshot, Own(context)), "as the source");
        IsRefused(() => differ.GetDifferences(Own(context), snapshot), "as the target");
        IsRefused(() => differ.HasDifferences(snapshot, Own(context)), "asked whether it differs");
        Assert.AreEqual(0, contributor.Resolved, "Nothing resolved it.");

        // The control: the snapshot as it was written diffs to nothing.
        Assert.IsFalse(differ.HasDifferences(Initialized(context, code), Own(context)));
    }

    /// <summary>The other way: a declaration of a table's contributor on the model, which has no table to resolve it in.</summary>
    [TestMethod]
    [DataRow(Provider.Npgsql), DataRow(Provider.SqlServer), DataRow(Provider.Sqlite)]
    public void A_snapshot_with_a_declaration_of_a_table_on_the_model_is_refused(Provider provider)
    {
        using var context = Context<DeclarationPlaceModels.NoDefaultSchema>(provider);
        var snapshot = Initialized(context, OnTheModel(Snapshots.Written(context).Code, DeclarationPlaceModels.Trigger));
        var differ = context.GetService<IMigrationsModelDiffer>();

        void IsRefused(Action diff, string because)
        {
            var error = Assert.ThrowsExactly<InvalidOperationException>(diff, because);
            StringAssert.StartsWith(error.Message, $"The model carries a declaration of 'Test.Guard', '{DeclarationCodec.Key(DeclarationPlaceModels.Trigger)}'", because);
            StringAssert.Contains(error.Message, "derives from SchemaContributor: it resolves its objects in a table", because);
        }

        IsRefused(() => differ.GetDifferences(snapshot, Own(context)), "as the source");
        IsRefused(() => differ.GetDifferences(Own(context), snapshot), "as the target");
        IsRefused(() => differ.HasDifferences(snapshot, Own(context)), "asked whether it differs");
    }

    private static IRelationalModel Initialized(DbContext context, string code)
        => context.GetService<IModelRuntimeInitializer>()
            .Initialize(Snapshots.Compile(code), designTime: true, validationLogger: null)
            .GetRelationalModel();

    private static string Annotation(ISchemaObject declaration, string on)
        => $"{on}.HasAnnotation(@\"{DeclarationCodec.Key(declaration)}\", @\"{((string)DeclarationCodec.Value(declaration)).Replace("\"", "\"\"")}\");";

    /// <summary>The snapshot's code with the declaration as an annotation of its one entity type, as a hand edit puts it there.</summary>
    private static string OnTheEntityType(string code, ISchemaObject declaration)
    {
        var table = new Regex(@"^(\s*)b\.ToTable\([^\n]*\n", RegexOptions.Multiline);
        Assert.AreEqual(1, table.Matches(code).Count, code);
        return table.Replace(code, match => match.Value + match.Groups[1].Value + Annotation(declaration, "b") + "\n");
    }

    /// <summary>The snapshot's code with the declaration as an annotation of the model.</summary>
    private static string OnTheModel(string code, ISchemaObject declaration)
    {
        const string pragma = "#pragma warning disable 612, 618\n";
        Assert.AreEqual(1, Regex.Matches(code, Regex.Escape(pragma)).Count, code);
        return code.Replace(pragma, pragma + Annotation(declaration, "modelBuilder") + "\n");
    }
}
