using CodoMetis.EFCore.SchemaKit.Migrations.Internal;
using CodoMetis.EFCore.SchemaKit.Tests.Harness;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Metadata;
using Microsoft.EntityFrameworkCore.Metadata.Conventions.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.EntityFrameworkCore.Migrations.Internal;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace CodoMetis.EFCore.SchemaKit.Tests.Wiring;

/// <summary>
/// The conditions spike A measured (issue 16), held against the real host on Npgsql, SQL Server and
/// SQLite: who ends up outermost, what another package's registration becomes, and where a
/// displacement is refused. No database is contacted; models are built and scripts generated.
/// </summary>
[TestClass]
[DoNotParallelize]
public sealed class WiringConditionTests
{
    private sealed class T01; private sealed class T02; private sealed class T03; private sealed class T04;
    private sealed class T05; private sealed class T06; private sealed class T07; private sealed class T08;
    private sealed class T09; private sealed class T10; private sealed class T11; private sealed class T12;
    private sealed class T13; private sealed class T14; private sealed class T15; private sealed class T16;
    private sealed class T17; private sealed class T18; private sealed class T19; private sealed class T20;
    private sealed class T21; private sealed class T22; private sealed class T23; private sealed class T24;
    private sealed class T25; private sealed class T26; private sealed class T27;

    // ---- the plain case, both call orders -------------------------------------------------------

    [TestMethod, DataRow(Provider.Npgsql), DataRow(Provider.SqlServer), DataRow(Provider.Sqlite)]
    public void C01_provider_then_schemakit(Provider provider)
    {
        using var context = new Ctx<T01>(Setup.Options<T01>().Use(provider).UseSchemaKit().Options);
        Setup.AssertOwned(Setup.Observe(context), provider);
    }

    [TestMethod, DataRow(Provider.Npgsql), DataRow(Provider.SqlServer), DataRow(Provider.Sqlite)]
    public void C02_schemakit_then_provider(Provider provider)
    {
        var builder = Setup.Options<T02>();
        builder.UseSchemaKit();
        using var context = new Ctx<T02>(builder.Use(provider).Options);
        Setup.AssertOwned(Setup.Observe(context), provider);
    }

    [TestMethod, DataRow(Provider.Npgsql), DataRow(Provider.SqlServer), DataRow(Provider.Sqlite)]
    public void C03_no_schemakit_fails_at_the_declaration(Provider provider)
    {
        using var context = new Ctx<T03>(Setup.Options<T03>().Use(provider).Options);
        var error = Assert.ThrowsExactly<InvalidOperationException>(() => _ = context.Model);
        StringAssert.Contains(error.Message, "UseSchemaKit() is not on this context's options");
    }

    /// <summary>The table of <see cref="Ctx{TTest}" /> and no declaration: the two differ in nothing EF Core's own differ sees.</summary>
    private sealed class Undeclared(DbContextOptions<Undeclared> options) : DbContext(options)
    {
        public DbSet<Thing> Things => Set<Thing>();
    }

    /// <summary>
    /// Against no model at all the table alone is a difference, and a model against itself is none
    /// whoever answers: neither says who answered. The pair here differs in the declaration only,
    /// so a <c>HasDifferences</c> that hands on the inner differ's answer says "no changes" (#107).
    /// </summary>
    [TestMethod, DataRow(Provider.Npgsql), DataRow(Provider.SqlServer), DataRow(Provider.Sqlite)]
    public void C04_has_differences_sees_the_declaration(Provider provider)
    {
        using var declared = new Ctx<T04>(Setup.Options<T04>().Use(provider).UseSchemaKit().Options);
        using var undeclared = new Undeclared(new DbContextOptionsBuilder<Undeclared>().Use(provider).UseSchemaKit().Options);
        var with    = declared.GetService<IDesignTimeModel>().Model.GetRelationalModel();
        var without = undeclared.GetService<IDesignTimeModel>().Model.GetRelationalModel();
        var differ  = (SchemaKitModelDiffer)declared.GetService<IMigrationsModelDiffer>();

        Assert.IsFalse(differ.Inner.HasDifferences(without, with), "The premise: the inner differ sees no change.");
        Assert.IsTrue(differ.HasDifferences(without, with));
        Assert.IsTrue(differ.HasDifferences(with, without), "Taking the declaration away is a change too.");
        Assert.IsFalse(differ.HasDifferences(with, with));
    }

    // ---- another package's ReplaceService ---------------------------------------------------------

    [TestMethod, DataRow(Provider.Npgsql), DataRow(Provider.SqlServer), DataRow(Provider.Sqlite)]
    public void C05_replace_service_before_schemakit_becomes_the_inner(Provider provider)
    {
        var builder = Setup.Options<T05>().Use(provider);
        builder.ReplaceService<IMigrationsModelDiffer, OtherDiffer>();
        using var context = new Ctx<T05>(builder.UseSchemaKit().Options);

        var seen = Setup.Observe(context);
        Setup.AssertOwned(seen, provider, innerDiffer: nameof(OtherDiffer));
        Assert.IsTrue(seen.HasOtherPackage, "The other package's operation was lost.");
    }

    [TestMethod, DataRow(Provider.Npgsql), DataRow(Provider.SqlServer), DataRow(Provider.Sqlite)]
    public void C06_replace_service_after_schemakit_is_refused(Provider provider)
    {
        var builder = Setup.Options<T06>().Use(provider);
        builder.UseSchemaKit();
        builder.ReplaceService<IMigrationsModelDiffer, OtherDiffer>();

        // Validate runs when the context is constructed: the constructor asks for the internal
        // service provider, and EF validates the options before building it.
        var error = Assert.ThrowsExactly<InvalidOperationException>(() => new Ctx<T06>(builder.Options));
        StringAssert.Contains(error.Message, "was called after UseSchemaKit() and displaced it");
    }

    [TestMethod, DataRow(Provider.Npgsql), DataRow(Provider.SqlServer), DataRow(Provider.Sqlite)]
    public void C07_type_specific_replace_before_schemakit_becomes_the_inner(Provider provider)
    {
        var builder = Setup.Options<T07>().Use(provider);
        builder.ReplaceService<IMigrationsModelDiffer, MigrationsModelDiffer, OtherDiffer>();
        using var context = new Ctx<T07>(builder.UseSchemaKit().Options);

        var seen = Setup.Observe(context);
        Setup.AssertOwned(seen, provider, innerDiffer: nameof(OtherDiffer));
        Assert.IsTrue(seen.HasOtherPackage);
    }

    [TestMethod, DataRow(Provider.Npgsql), DataRow(Provider.SqlServer), DataRow(Provider.Sqlite)]
    public void C08_type_specific_replace_after_schemakit_becomes_the_inner(Provider provider)
    {
        var builder = Setup.Options<T08>().Use(provider);
        builder.UseSchemaKit();
        builder.ReplaceService<IMigrationsModelDiffer, MigrationsModelDiffer, OtherDiffer>();
        using var context = new Ctx<T08>(builder.Options);

        var seen = Setup.Observe(context);
        Setup.AssertOwned(seen, provider, innerDiffer: nameof(OtherDiffer));
        Assert.IsTrue(seen.HasOtherPackage);
    }

    // ---- another extension that registers a differ directly ---------------------------------------

    [TestMethod]
    [DataRow(Provider.Npgsql, false), DataRow(Provider.SqlServer, false), DataRow(Provider.Sqlite, false)]
    [DataRow(Provider.Npgsql, true), DataRow(Provider.SqlServer, true), DataRow(Provider.Sqlite, true)]
    public void C09_direct_registration_after_schemakit_becomes_the_inner(Provider provider, bool throughFactory)
    {
        var builder = Setup.Options<T09>().Use(provider);
        builder.UseSchemaKit();
        ((IDbContextOptionsBuilderInfrastructure)builder).AddOrUpdateExtension(new OtherOptionsExtension(throughFactory));
        using var context = new Ctx<T09>(builder.Options);

        var seen = Setup.Observe(context);
        Setup.AssertOwned(seen, provider, innerDiffer: nameof(OtherDiffer));
        Assert.IsTrue(seen.HasOtherPackage);
    }

    [TestMethod]
    [DataRow(Provider.Npgsql, false), DataRow(Provider.SqlServer, false), DataRow(Provider.Sqlite, false)]
    [DataRow(Provider.Npgsql, true), DataRow(Provider.SqlServer, true), DataRow(Provider.Sqlite, true)]
    public void C10_direct_registration_before_the_provider_becomes_the_inner(Provider provider, bool throughFactory)
    {
        var builder = Setup.Options<T10>();
        ((IDbContextOptionsBuilderInfrastructure)builder).AddOrUpdateExtension(new OtherOptionsExtension(throughFactory));
        using var context = new Ctx<T10>(builder.Use(provider).UseSchemaKit().Options);

        var seen = Setup.Observe(context);
        Setup.AssertOwned(seen, provider, innerDiffer: nameof(OtherDiffer));
        Assert.IsTrue(seen.HasOtherPackage);
    }

    // ---- how the context is registered ------------------------------------------------------------

    [TestMethod, DataRow(Provider.Npgsql), DataRow(Provider.SqlServer), DataRow(Provider.Sqlite)]
    public void C11_add_db_context(Provider provider)
    {
        using var services = new ServiceCollection()
            .AddDbContext<Ctx<T11>>(o => o.Use(provider).UseSchemaKit())
            .BuildServiceProvider();

        for (var i = 0; i < 2; i++)
        {
            using var scope = services.CreateScope();
            Setup.AssertOwned(Setup.Observe(scope.ServiceProvider.GetRequiredService<Ctx<T11>>()), provider);
        }
    }

    [TestMethod, DataRow(Provider.Npgsql), DataRow(Provider.SqlServer), DataRow(Provider.Sqlite)]
    public void C12_pooled_context_reused(Provider provider)
    {
        using var services = new ServiceCollection()
            .AddDbContextPool<Ctx<T12>>(o => o.Use(provider).UseSchemaKit(), poolSize: 1)
            .BuildServiceProvider();

        DbContext? first = null;
        for (var i = 0; i < 3; i++)
        {
            using var scope = services.CreateScope();
            var context = scope.ServiceProvider.GetRequiredService<Ctx<T12>>();
            first ??= context;
            Setup.AssertOwned(Setup.Observe(context), provider);
            if (i > 0) Assert.AreSame(first, context, "The pool handed out a new instance; the reuse case was not exercised.");
        }
    }

    [TestMethod, DataRow(Provider.Npgsql), DataRow(Provider.SqlServer), DataRow(Provider.Sqlite)]
    public void C13_context_factory(Provider provider)
    {
        using var services = new ServiceCollection()
            .AddDbContextFactory<Ctx<T13>>(o => o.Use(provider).UseSchemaKit())
            .BuildServiceProvider();
        var factory = services.GetRequiredService<IDbContextFactory<Ctx<T13>>>();

        for (var i = 0; i < 2; i++)
        {
            using var context = factory.CreateDbContext();
            Setup.AssertOwned(Setup.Observe(context), provider);
        }
    }

    // ---- UseInternalServiceProvider -----------------------------------------------------------------

    [TestMethod, DataRow(Provider.Npgsql), DataRow(Provider.SqlServer), DataRow(Provider.Sqlite)]
    public void C14_internal_service_provider_with_schemakit_added(Provider provider)
    {
        using var internalProvider = new ServiceCollection().AddProvider(provider).AddTestKit().AddEntityFrameworkSchemaKit().BuildServiceProvider();
        var builder = Setup.Options<T14>().Use(provider);
        builder.UseInternalServiceProvider(internalProvider);
        using var context = new Ctx<T14>(builder.UseSchemaKit().Options);

        Setup.AssertOwned(Setup.Observe(context), provider);
    }

    /// <summary>
    /// A second call captured SchemaKit's own decorators as the inner services, and the differ
    /// built itself until the process ended with a stack overflow (#234).
    /// </summary>
    [TestMethod, DataRow(Provider.Npgsql), DataRow(Provider.SqlServer), DataRow(Provider.Sqlite)]
    public void C22_internal_service_provider_with_schemakit_added_twice(Provider provider)
    {
        using var internalProvider = new ServiceCollection().AddProvider(provider).AddTestKit()
            .AddEntityFrameworkSchemaKit().AddEntityFrameworkSchemaKit().BuildServiceProvider();
        var builder = Setup.Options<T22>().Use(provider);
        builder.UseInternalServiceProvider(internalProvider);
        using var context = new Ctx<T22>(builder.UseSchemaKit().Options);

        Setup.AssertOwned(Setup.Observe(context), provider);
    }

    [TestMethod, DataRow(Provider.Npgsql), DataRow(Provider.SqlServer), DataRow(Provider.Sqlite)]
    public void C15_internal_service_provider_without_schemakit_is_refused(Provider provider)
    {
        using var internalProvider = new ServiceCollection().AddProvider(provider).AddTestKit().BuildServiceProvider();
        var builder = Setup.Options<T15>().Use(provider);
        builder.UseInternalServiceProvider(internalProvider);
        builder.UseSchemaKit();

        var error = Assert.ThrowsExactly<InvalidOperationException>(() => new Ctx<T15>(builder.Options));
        StringAssert.Contains(error.Message, "has no SchemaKit services");
    }

    [TestMethod, DataRow(Provider.Npgsql), DataRow(Provider.SqlServer), DataRow(Provider.Sqlite)]
    public void C16_schemakit_called_before_use_internal_service_provider_is_refused_by_ef(Provider provider)
    {
        using var internalProvider = new ServiceCollection().AddProvider(provider).AddTestKit().AddEntityFrameworkSchemaKit().BuildServiceProvider();
        var builder = Setup.Options<T16>().Use(provider);
        builder.UseSchemaKit();                                  // records ReplaceService entries
        builder.UseInternalServiceProvider(internalProvider);   // which EF refuses beside this

        var error = Assert.ThrowsExactly<InvalidOperationException>(() => new Ctx<T16>(builder.Options));
        StringAssert.Contains(error.Message, "ReplaceService");
    }

    // ---- what only the resolve-time check catches ---------------------------------------------------

    /// <summary>
    /// With a caller-owned provider there is no ReplaceService pass to put SchemaKit back on top: a
    /// registration added after AddEntityFrameworkSchemaKit() wins, and Validate cannot see it. The
    /// contexts that build no model of their own are in <see cref="WiringGridTests" />.
    /// </summary>
    [TestMethod, DataRow(Provider.Npgsql), DataRow(Provider.SqlServer), DataRow(Provider.Sqlite)]
    public void C20_internal_service_provider_with_a_later_registration_is_refused_at_model_build(Provider provider)
    {
        using var internalProvider = new ServiceCollection()
            .AddProvider(provider)
            .AddTestKit()
            .AddEntityFrameworkSchemaKit()
            .AddScoped<IMigrationsModelDiffer, OtherDiffer>()
            .BuildServiceProvider();
        var builder = Setup.Options<T20>().Use(provider);
        builder.UseInternalServiceProvider(internalProvider);
        using var context = new Ctx<T20>(builder.UseSchemaKit().Options);

        var error = Assert.ThrowsExactly<InvalidOperationException>(() => _ = context.Model);
        StringAssert.Contains(error.Message, "OtherDiffer', not SchemaKit's");
    }

    /// <summary>A replacement keyed on SchemaKit's own type rewrites SchemaKit's registration.</summary>
    [TestMethod, DataRow(Provider.Npgsql), DataRow(Provider.SqlServer), DataRow(Provider.Sqlite)]
    public void C21_replace_service_keyed_on_schemakits_type_is_refused_at_model_build(Provider provider)
    {
        var builder = Setup.Options<T21>().Use(provider);
        builder.UseSchemaKit();
        builder.ReplaceService<IMigrationsModelDiffer, SchemaKitModelDiffer, OtherDiffer>();
        using var context = new Ctx<T21>(builder.Options);

        var error = Assert.ThrowsExactly<InvalidOperationException>(() => _ = context.Model);
        StringAssert.Contains(error.Message, "OtherDiffer', not SchemaKit's");
    }

    // ---- the model cache ------------------------------------------------------------------------------

    [TestMethod, DataRow(Provider.Npgsql), DataRow(Provider.SqlServer), DataRow(Provider.Sqlite)]
    public void C17_cache_hit_builds_no_model_and_keeps_the_decorators(Provider provider)
    {
        var options = Setup.Options<T17>().Use(provider).UseSchemaKit().Options;

        var before = ModelBuildCounter.Builds;
        using (var first = new Ctx<T17>(options)) Setup.AssertOwned(Setup.Observe(first), provider);
        var afterFirst = ModelBuildCounter.Builds;
        using (var second = new Ctx<T17>(options)) Setup.AssertOwned(Setup.Observe(second), provider);

        Assert.AreEqual(1, afterFirst - before, "The model should be built once.");
        Assert.AreEqual(afterFirst, ModelBuildCounter.Builds, "A cache hit should not build the model again.");
    }

    /// <summary>
    /// The residual, measured: a model cache shared between options with and without SchemaKit hands
    /// the stamped model to the context without it. Nothing of SchemaKit runs there.
    /// </summary>
    [TestMethod, DataRow(Provider.Npgsql), DataRow(Provider.SqlServer), DataRow(Provider.Sqlite)]
    public void C18_shared_memory_cache_carries_a_stamped_model_to_unwired_options(Provider provider)
    {
        using var cache = new MemoryCache(new MemoryCacheOptions());
        var wired   = Setup.Options<T18>().Use(provider).UseSchemaKit().UseMemoryCache(cache).Options;
        var unwired = Setup.Options<T18>().Use(provider).UseMemoryCache(cache).Options;

        using (var first = new Ctx<T18>(wired)) Setup.AssertOwned(Setup.Observe(first), provider);

        using var second = new Ctx<T18>(unwired);
        var seen = Setup.Observe(second);                       // no exception: the cached model carries the stamp
        Assert.AreNotEqual(nameof(SchemaKitModelDiffer), seen.OuterDiffer);
        Assert.IsFalse(seen.HasTestObject, "Expected the silent omission this condition documents.");
    }

    /// <summary>
    /// The same residual without a cache: options without SchemaKit that are handed the design-time
    /// model of a wired context. A record of what no plugin can guard, since none is there.
    /// </summary>
    [TestMethod, DataRow(Provider.Npgsql), DataRow(Provider.SqlServer), DataRow(Provider.Sqlite)]
    public void C23_unwired_options_handed_a_wired_contexts_model_leave_the_object_out(Provider provider)
    {
        IModel model;
        using (var wired = new Ctx<T23>(Setup.Options<T23>().Use(provider).UseSchemaKit().Options))
            model = wired.GetService<IDesignTimeModel>().Model;

        using var unwired = new Ctx<T23>(Setup.Options<T23>().Use(provider).UseModel(model).Options);
        var seen = Setup.Observe(unwired);
        Assert.AreNotEqual(nameof(SchemaKitModelDiffer), seen.OuterDiffer);
        Assert.IsFalse(seen.HasTestObject, "Expected the silent omission this condition documents.");
    }

    // ---- what the check makes ----------------------------------------------------------------------------

    /// <summary>
    /// Every context that reads its model is checked, and one that builds none does not make the
    /// other package's services for it: a context is made for each request (#599).
    /// </summary>
    [TestMethod, DataRow(Provider.Npgsql), DataRow(Provider.SqlServer), DataRow(Provider.Sqlite)]
    public void C24_a_context_that_builds_no_model_does_not_make_the_inner_services(Provider provider)
    {
        var made = 0;
        using var internalProvider = new ServiceCollection().AddProvider(provider).AddTestKit()
            .AddScoped<IMigrationsModelDiffer>(p => { made++; return ActivatorUtilities.CreateInstance<OtherDiffer>(p); })
            .AddEntityFrameworkSchemaKit().BuildServiceProvider();
        var builder = Setup.Options<T24>().Use(provider);
        builder.UseInternalServiceProvider(internalProvider);
        builder.UseSchemaKit();

        for (var i = 0; i < 3; i++)
        {
            using var context = new Ctx<T24>(builder.Options);
            _ = context.Model;
        }

        Assert.AreEqual(1, made);
    }

    /// <summary>A provider that brings no differ, as one that is not relational does not.</summary>
    private sealed class NoDiffer : IDbContextOptionsExtension
    {
        public DbContextOptionsExtensionInfo Info => field ??= new ExtensionInfo(this);
        public void ApplyServices(IServiceCollection services) => services.RemoveAll<IMigrationsModelDiffer>();
        public void Validate(IDbContextOptions options) { }

        private sealed class ExtensionInfo(IDbContextOptionsExtension extension) : DbContextOptionsExtensionInfo(extension)
        {
            public override bool IsDatabaseProvider => false;
            public override string LogFragment => "";
            public override int GetServiceProviderHashCode() => 0;
            public override bool ShouldUseSameServiceProvider(DbContextOptionsExtensionInfo other) => other is ExtensionInfo;
            public override void PopulateDebugInfo(IDictionary<string, string> debugInfo) { }
        }
    }

    /// <summary>Options with nothing to wrap are refused where the model is built, and not at a first diff that never comes.</summary>
    [TestMethod, DataRow(Provider.Npgsql), DataRow(Provider.SqlServer), DataRow(Provider.Sqlite)]
    public void C25_options_with_nothing_to_wrap_are_refused_at_model_build(Provider provider)
    {
        var builder = Setup.Options<T25>().Use(provider);
        ((IDbContextOptionsBuilderInfrastructure)builder).AddOrUpdateExtension(new NoDiffer());
        using var context = new Ctx<T25>(builder.UseSchemaKit().Options);

        var error = Assert.ThrowsExactly<InvalidOperationException>(() => _ = context.Model);
        StringAssert.Contains(error.Message, "No IMigrationsModelDiffer is registered for SchemaKit to wrap");
    }

    /// <summary>A stranger's differ that builds models of its own, and takes what makes a convention set.</summary>
    private sealed class DifferWithConventions(IServiceProvider services, IConventionSetBuilder conventions) : IMigrationsModelDiffer
    {
        private readonly OtherDiffer _inner = ActivatorUtilities.CreateInstance<OtherDiffer>(services);
        public IConventionSetBuilder Conventions => conventions;
        public bool HasDifferences(IRelationalModel? source, IRelationalModel? target) => _inner.HasDifferences(source, target);
        public IReadOnlyList<Microsoft.EntityFrameworkCore.Migrations.Operations.MigrationOperation> GetDifferences(IRelationalModel? source, IRelationalModel? target)
            => _inner.GetDifferences(source, target);
    }

    /// <summary>
    /// The check is asked while the context's convention set is being made, and this differ needs the
    /// set: made for the check, it would have the container make the set inside itself. Before
    /// SchemaKit it is the inner; behind it, it is refused as any other.
    /// </summary>
    [TestMethod, DataRow(Provider.Npgsql), DataRow(Provider.SqlServer), DataRow(Provider.Sqlite)]
    public void C26_a_differ_that_needs_the_convention_set_is_kept_before_and_refused_after(Provider provider)
    {
        var builder = Setup.Options<T26>().Use(provider);
        builder.ReplaceService<IMigrationsModelDiffer, DifferWithConventions>();
        using var context = new Ctx<T26>(builder.UseSchemaKit().Options);

        Setup.AssertOwned(Setup.Observe(context), provider, innerDiffer: nameof(DifferWithConventions));

        using var internalProvider = new ServiceCollection().AddProvider(provider).AddTestKit().AddEntityFrameworkSchemaKit()
            .AddScoped<IMigrationsModelDiffer, DifferWithConventions>().BuildServiceProvider();
        var displaced = Setup.Options<T26>().Use(provider);
        displaced.UseInternalServiceProvider(internalProvider);
        using var refused = new Ctx<T26>(displaced.UseSchemaKit().Options);
        StringAssert.Contains(Assert.ThrowsExactly<InvalidOperationException>(() => _ = refused.Model).Message, "DifferWithConventions', not SchemaKit's");
    }

    /// <summary>
    /// A provider has what its collection held when it was built. What the collection gets
    /// afterwards, for another provider, is not this one's: the check asks the services and never
    /// the collection.
    /// </summary>
    [TestMethod, DataRow(Provider.Npgsql), DataRow(Provider.SqlServer), DataRow(Provider.Sqlite)]
    public void C27_a_registration_added_after_a_provider_was_built_is_not_that_providers(Provider provider)
    {
        var services = new ServiceCollection().AddProvider(provider).AddTestKit().AddEntityFrameworkSchemaKit();
        using var before = services.BuildServiceProvider();
        using var after  = services.AddScoped<IMigrationsModelDiffer, OtherDiffer>().BuildServiceProvider();

        DbContextOptions<Ctx<T27>> Options(IServiceProvider own)
        {
            var builder = Setup.Options<T27>().Use(provider);
            builder.UseInternalServiceProvider(own);
            return builder.UseSchemaKit().Options;
        }

        using (var context = new Ctx<T27>(Options(before))) Setup.AssertOwned(Setup.Observe(context), provider);
        using var displaced = new Ctx<T27>(Options(after));
        StringAssert.Contains(Assert.ThrowsExactly<InvalidOperationException>(() => _ = displaced.Model).Message, "OtherDiffer', not SchemaKit's");
    }

    [TestMethod, DataRow(Provider.Npgsql), DataRow(Provider.SqlServer), DataRow(Provider.Sqlite)]
    public void C19_use_schemakit_twice_is_the_same_as_once(Provider provider)
    {
        var builder = Setup.Options<T19>().Use(provider);
        builder.ReplaceService<IMigrationsModelDiffer, OtherDiffer>();
        builder.UseSchemaKit();
        using var context = new Ctx<T19>(builder.UseSchemaKit().Options);

        Setup.AssertOwned(Setup.Observe(context), provider, innerDiffer: nameof(OtherDiffer));
    }
}
