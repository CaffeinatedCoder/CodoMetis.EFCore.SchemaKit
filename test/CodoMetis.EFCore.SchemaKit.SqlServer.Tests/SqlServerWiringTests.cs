using CodoMetis.EFCore.SchemaKit.SqlServer.Tests.Harness;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.Extensions.DependencyInjection;

namespace CodoMetis.EFCore.SchemaKit.SqlServer.Tests;

/// <summary>
/// <c>UseSqlServer(…, o => o.UseSchemaKit())</c> is the whole registration (#377): the kernel's
/// decorators outermost, and SQL Server's dialect in place of the kernel's. The package declares
/// no object yet, so it adds no contributor.
/// </summary>
[TestClass]
[DoNotParallelize]
public sealed class SqlServerWiringTests
{
    private static string Script(DbContext context) => context.Database.GenerateCreateScript();

    private static void IsWired(DbContext context)
    {
        Assert.AreEqual("SchemaKitModelDiffer", context.GetService<IMigrationsModelDiffer>().GetType().Name);
        Assert.AreEqual("SchemaKitSqlGenerator", context.GetService<IMigrationsSqlGenerator>().GetType().Name);
        Assert.AreEqual("SqlServerSchemaDialect", context.Dialect().GetType().Name);
    }

    /// <summary>
    /// A context wired with the package builds its model: the kernel's convention stamps it,
    /// which is what a declaration asks for first, and every path that writes DDL goes through
    /// the kernel's decorators.
    /// </summary>
    [TestMethod]
    public void The_provider_builders_call_wires_the_kernel_and_the_dialect()
    {
        using var context = Contexts.Of<Models.Sales>();

        Assert.AreEqual("1", context.DesignTimeModel().FindAnnotation("CodoMetis:SchemaKit")?.Value);
        IsWired(context);

        var script = Script(context);
        StringAssert.Contains(script, "CREATE TABLE [Orders]");
        StringAssert.Contains(script, "CREATE SEQUENCE [OrderNumbers]");

        // The model against itself: the differ the context hands out finds nothing to do.
        Assert.IsFalse(context.GetService<IMigrationsModelDiffer>().HasDifferences(
            context.DesignTimeModel().GetRelationalModel(), context.DesignTimeModel().GetRelationalModel()));

        // No object yet (#378): nothing can be declared for this package.
        Assert.AreEqual(0, context.GetService<IEnumerable<ISchemaContributor>>().Count());
    }

    /// <summary>
    /// The control of the test above: the kernel's own call, written after <c>UseSqlServer</c>
    /// instead of inside it, compiles and wires the kernel alone. The dialect is then the
    /// kernel's, which knows nothing of SQL Server.
    /// </summary>
    [TestMethod]
    public void The_kernels_call_alone_leaves_the_kernels_dialect()
    {
        using var context = Contexts.KernelAlone<Models.Sales>();

        Assert.AreEqual("SchemaKitModelDiffer", context.GetService<IMigrationsModelDiffer>().GetType().Name);
        Assert.AreEqual("SchemaDialect", context.Dialect().GetType().Name);
        Assert.IsNull(context.Dialect().DefaultSchema);
    }

    /// <summary>Either order of the two calls leaves SQL Server's dialect in place: the kernel's is added with TryAdd, this one replaces.</summary>
    [TestMethod]
    public void The_kernels_call_before_or_after_changes_nothing()
    {
        var before = new DbContextOptionsBuilder<Db<Models.Sales>>().UseSchemaKit().UseSqlServer(Contexts.Offline, o => o.UseSchemaKit());
        var after = new DbContextOptionsBuilder<Db<Models.Sales>>().UseSqlServer(Contexts.Offline, o => o.UseSchemaKit()).UseSchemaKit();
        var twice = new DbContextOptionsBuilder<Db<Models.Sales>>().UseSqlServer(Contexts.Offline, o => o.UseSchemaKit().UseSchemaKit());

        foreach (var builder in new[] { before, after, twice })
        {
            using var context = new Db<Models.Sales>(builder.ConfigureWarnings(w => w.Ignore(CoreEventId.ManyServiceProvidersCreatedWarning)).Options);

            IsWired(context);
            StringAssert.Contains(Script(context), "CREATE TABLE [Orders]");
        }
    }

    [TestMethod]
    public void A_caller_owned_provider_takes_one_call_for_both_packages()
    {
        var provider = new ServiceCollection().AddEntityFrameworkSqlServer().AddEntityFrameworkSchemaKitSqlServer().BuildServiceProvider();
        using var context = new Db<Models.Sales>(new DbContextOptionsBuilder<Db<Models.Sales>>()
            .ConfigureWarnings(w => w.Ignore(CoreEventId.ManyServiceProvidersCreatedWarning))
            .UseInternalServiceProvider(provider)
            .UseSqlServer(Contexts.Offline, o => o.UseSchemaKit())
            .Options);

        IsWired(context);
        StringAssert.Contains(Script(context), "CREATE TABLE [Orders]");
    }

    /// <summary>
    /// On a caller-owned provider the collection is what registers: with the kernel's call alone
    /// in it, the dialect is the kernel's, whatever the options say. The control of the test
    /// above and of the next one.
    /// </summary>
    [TestMethod]
    public void A_caller_owned_provider_with_the_kernels_call_alone_has_the_kernels_dialect()
    {
        var provider = new ServiceCollection().AddEntityFrameworkSqlServer().AddEntityFrameworkSchemaKit().BuildServiceProvider();
        using var context = new Db<Models.Sales>(new DbContextOptionsBuilder<Db<Models.Sales>>()
            .ConfigureWarnings(w => w.Ignore(CoreEventId.ManyServiceProvidersCreatedWarning))
            .UseInternalServiceProvider(provider)
            .UseSqlServer(Contexts.Offline, o => o.UseSchemaKit())
            .Options);

        Assert.AreEqual("SchemaDialect", context.Dialect().GetType().Name);
    }

    /// <summary>
    /// The kernel's call beside the package's, in either order, or the package's twice: a second
    /// registration captured SchemaKit's own decorators as the inner services, and the process
    /// ended with a stack overflow (#234).
    /// </summary>
    [TestMethod, DataRow("kernel, then package"), DataRow("package, then kernel"), DataRow("package twice")]
    public void A_second_registration_on_a_caller_owned_provider_changes_nothing(string calls)
    {
        var services = new ServiceCollection().AddEntityFrameworkSqlServer();
        _ = calls switch
        {
            "kernel, then package" => services.AddEntityFrameworkSchemaKit().AddEntityFrameworkSchemaKitSqlServer(),
            "package, then kernel" => services.AddEntityFrameworkSchemaKitSqlServer().AddEntityFrameworkSchemaKit(),
            _                      => services.AddEntityFrameworkSchemaKitSqlServer().AddEntityFrameworkSchemaKitSqlServer(),
        };
        using var provider = services.BuildServiceProvider();
        using var context = new Db<Models.Sales>(new DbContextOptionsBuilder<Db<Models.Sales>>()
            .ConfigureWarnings(w => w.Ignore(CoreEventId.ManyServiceProvidersCreatedWarning))
            .UseInternalServiceProvider(provider)
            .UseSqlServer(Contexts.Offline, o => o.UseSchemaKit())
            .Options);

        IsWired(context);
        StringAssert.Contains(Script(context), "CREATE TABLE [Orders]");
    }

    /// <summary>
    /// What the package makes public is two registrations, and neither carries the mark of the
    /// experimental contract: a consumer writes both with nothing suppressed. The dialect and the
    /// options extension are internal. Beside them are the kinds of name the dialect claims
    /// under (#396), which a package that adds SQL Server objects of its own claims under too:
    /// they are the contract's, and marked.
    /// </summary>
    [TestMethod]
    public void The_public_surface_is_the_two_registrations_unmarked_and_the_kinds_of_name_marked()
    {
        var assembly = typeof(SchemaKitSqlServerDbContextOptionsBuilderExtensions).Assembly;
        var exported = assembly.GetExportedTypes();

        CollectionAssert.AreEquivalent(
            new[] { nameof(SchemaKitSqlServerDbContextOptionsBuilderExtensions), nameof(SchemaKitSqlServerServiceCollectionExtensions), nameof(SqlServerNameKinds) },
            exported.Select(type => type.Name).ToList());

        static bool Marked(System.Reflection.ICustomAttributeProvider member)
            => member.GetCustomAttributes(typeof(System.Diagnostics.CodeAnalysis.ExperimentalAttribute), inherit: false).Length > 0;

        CollectionAssert.AreEqual(new[] { nameof(SqlServerNameKinds) }, exported.Where(Marked).Select(type => type.Name).ToList(), "The public types that carry the experimental mark.");
        CollectionAssert.AreEquivalent(
            new[] { nameof(SqlServerNameKinds.SchemaObject), nameof(SqlServerNameKinds.Index) },
            typeof(SqlServerNameKinds).GetMembers(System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.Static | System.Reflection.BindingFlags.DeclaredOnly)
                .Where(member => member is not System.Reflection.MethodInfo { IsSpecialName: true })
                .Select(member => member.Name)
                .ToList());
        Assert.AreNotSame(SqlServerNameKinds.SchemaObject, SqlServerNameKinds.Index);

        var methods = exported
            .Where(type => !Marked(type))
            .SelectMany(type => type.GetMethods(System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.Static | System.Reflection.BindingFlags.DeclaredOnly))
            .ToList();
        CollectionAssert.AreEquivalent(new[] { "UseSchemaKit", "AddEntityFrameworkSchemaKitSqlServer" }, methods.Select(method => method.Name).ToList());

        foreach (var method in methods)
        {
            Assert.IsFalse(Marked(method), $"{method.Name} carries the experimental mark.");
            foreach (var type in method.GetParameters().Select(parameter => parameter.ParameterType).Append(method.ReturnType))
                Assert.IsFalse(Marked(type), $"{method.Name} shows {type.Name}, which carries the experimental mark.");
        }
    }
}
