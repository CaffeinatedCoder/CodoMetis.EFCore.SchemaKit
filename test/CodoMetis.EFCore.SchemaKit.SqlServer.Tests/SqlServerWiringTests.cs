using CodoMetis.EFCore.SchemaKit.SqlServer.Tests.Harness;
using CodoMetis.EFCore.SchemaKit.Tests.Harness;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.Extensions.DependencyInjection;

namespace CodoMetis.EFCore.SchemaKit.SqlServer.Tests;

/// <summary>
/// <c>UseSqlServer(…, o => o.UseSchemaKit())</c> is the whole registration (#377): the kernel's
/// decorators outermost, SQL Server's dialect in place of the kernel's, and the contributor of
/// the package's one object, the index (#378).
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

        // The one object of the package (#378), and nothing else: it reads no annotation of 5.x yet.
        CollectionAssert.AreEqual(
            new[] { "SqlServer.Index" },
            context.GetService<IEnumerable<ISchemaContributor>>().Select(contributor => contributor.Owner).ToList());
    }

    private const string CreateByNumber = "CREATE NONCLUSTERED INDEX [IX_invoices_number] ON [Invoices] ([Number]) INCLUDE ([Total]);";

    /// <summary>
    /// The registration is what makes a declaration reach the DDL: with it the create script has
    /// the index, on the options' own provider and on a caller-owned one.
    /// </summary>
    [TestMethod]
    public void A_declared_index_reaches_the_create_script_on_either_kind_of_provider()
    {
        using (var context = Contexts.Of<IndexModels.Indexed>())
            StringAssert.Contains(Script(context), CreateByNumber);

        using var provider = new ServiceCollection().AddEntityFrameworkSqlServer().AddEntityFrameworkSchemaKitSqlServer().BuildServiceProvider();
        using var owned = new Db<IndexModels.Indexed>(new DbContextOptionsBuilder<Db<IndexModels.Indexed>>()
            .ConfigureWarnings(w => w.Ignore(CoreEventId.ManyServiceProvidersCreatedWarning))
            .UseInternalServiceProvider(provider)
            .UseSqlServer(Contexts.Offline, o => o.UseSchemaKit())
            .Options);

        StringAssert.Contains(Script(owned), CreateByNumber);
    }

    /// <summary>
    /// A missing wiring fails at the declaration (the plan's third line). With the kernel's call
    /// alone the model is stamped and nothing renders an index, so <c>DeclareSqlServer</c> is
    /// refused where it is written, with the package to register named. With no call at all it
    /// is refused for the missing stamp.
    /// </summary>
    [TestMethod]
    public void Without_the_packages_registration_a_declaration_is_refused_where_it_is_written()
    {
        using var kernelAlone = Contexts.KernelAlone<IndexModels.Indexed>();
        var refusal = Assert.ThrowsExactly<InvalidOperationException>(() => kernelAlone.DesignTimeModel());
        StringAssert.Contains(refusal.Message, "SqlServer.Index");
        StringAssert.Contains(refusal.Message, "CodoMetis.EFCore.SchemaKit.SqlServer");

        using var unwired = new Db<IndexModels.Indexed>(new DbContextOptionsBuilder<Db<IndexModels.Indexed>>()
            .ConfigureWarnings(w => w.Ignore(CoreEventId.ManyServiceProvidersCreatedWarning))
            .UseSqlServer(Contexts.Offline)
            .Options);
        StringAssert.Contains(Assert.ThrowsExactly<InvalidOperationException>(() => unwired.DesignTimeModel()).Message, "UseSchemaKit");

        // On a caller-owned provider the collection is what registers: with the kernel's call
        // alone in it, the options' call does not bring the contributor.
        using var provider = new ServiceCollection().AddEntityFrameworkSqlServer().AddEntityFrameworkSchemaKit().BuildServiceProvider();
        using var owned = new Db<IndexModels.Indexed>(new DbContextOptionsBuilder<Db<IndexModels.Indexed>>()
            .ConfigureWarnings(w => w.Ignore(CoreEventId.ManyServiceProvidersCreatedWarning))
            .UseInternalServiceProvider(provider)
            .UseSqlServer(Contexts.Offline, o => o.UseSchemaKit())
            .Options);
        StringAssert.Contains(Assert.ThrowsExactly<InvalidOperationException>(() => owned.DesignTimeModel()).Message, "SqlServer.Index");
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
    /// What the package makes public: the two registrations, the index with its key and its
    /// compression, the factory, what the factory hands out, and the entry point. None of it
    /// carries the mark of the experimental contract (decided 2026-11-12): a consumer declares,
    /// reads and amends with nothing suppressed. The dialect, the contributor and the impact
    /// table are internal. The package's three findings, which a consumer reads out of a
    /// <c>SchemaValidationException</c>, are public and unmarked too (#400, #411, #405). Beside them
    /// are the kinds of name the dialect claims under (#396),
    /// which a package that adds SQL Server objects of its own claims under too: they are the
    /// contract's, and marked.
    /// </summary>
    [TestMethod]
    public void The_public_surface_is_the_registrations_and_the_index_unmarked_and_the_kinds_of_name_marked()
    {
        var assembly = typeof(SchemaKitSqlServerDbContextOptionsBuilderExtensions).Assembly;
        var exported = assembly.GetExportedTypes();

        CollectionAssert.AreEquivalent(
            new[]
            {
                nameof(SchemaKitSqlServerDbContextOptionsBuilderExtensions),
                nameof(SchemaKitSqlServerServiceCollectionExtensions),
                nameof(SqlServerNameKinds),
                nameof(ISqlServerObject),
                nameof(SqlServerIndex),
                nameof(SqlServerIndex.Clustered),
                nameof(SqlServerIndex.Nonclustered),
                nameof(SqlServerKey),
                "SqlServerKey`1",
                "ISqlServerKey`1",
                nameof(Compression),
                "SqlServerSchema`1",
                nameof(SqlServerSchema),
                "ISqlServerDeclaration`1",
                "SqlServerDeclaration`2",
                nameof(SqlServerDeclarationExtensions),
                "ISqlServerPredicate`1",
                "SqlServerPredicate`1",
                nameof(SqlServerIndexDeclarationExtensions),
                nameof(SecondClusteredIndex),
                nameof(FilterNotTaken),
                nameof(KeyNotTaken),
                nameof(CharacterNotCarried),
                nameof(MemberNotIndexed),
                nameof(TextNotCarried),
                nameof(CarriedColumnNotTaken),
                nameof(OptionNotTaken),
            },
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
            .SelectMany(type => type.GetMethods(System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.Static | System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.DeclaredOnly))
            .ToList();
        CollectionAssert.IsSubsetOf(
            new[] { "UseSchemaKit", "AddEntityFrameworkSchemaKitSqlServer", "DeclareSqlServer", "DeclareSqlServerUnchecked", "For", "Key", "Clustered", "Nonclustered", "Desc", "Map", "Where", "AndWhere", "AndWhereUnchecked" },
            methods.Select(method => method.Name).ToList());
        Assert.IsFalse(methods.Any(Marked), string.Join(", ", methods.Where(Marked).Select(method => method.Name)));

        // A condition is added on what the factory hands out where the declaration has one, a
        // nonclustered index: as a lambda, as a typed condition (#385) and as a bare Predicate
        // (#457), each in the declaration's own type.
        var onTheTypedPath = typeof(SqlServerIndexDeclarationExtensions).GetMethods(System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.Static | System.Reflection.BindingFlags.DeclaredOnly);
        CollectionAssert.AreEquivalent(
            new[] { "AndWhere(Expression`1)", "AndWhere(ISqlServerPredicate`1)", "AndWhereUnchecked(Predicate)" },
            onTheTypedPath.Select(method => $"{method.Name}({method.GetParameters()[1].ParameterType.Name})").ToList());
        foreach (var method in onTheTypedPath)
        {
            Assert.AreEqual("SqlServerDeclaration`2", method.GetParameters()[0].ParameterType.Name, method.Name);
            Assert.AreEqual(typeof(SqlServerIndex.Nonclustered), method.GetParameters()[0].ParameterType.GetGenericArguments()[1], method.Name);
            Assert.AreEqual(method.GetParameters()[0].ParameterType, method.ReturnType, method.Name);
        }

        // One member of an unmarked type is the contract's: the spelling, for a package that adds
        // SQL Server declarations of its own. A consumer writes a lambda into the factory and
        // never names it, so the mark is on the member.
        var spelling = typeof(SqlServerSchema).GetProperty(nameof(SqlServerSchema.Spelling))!;
        Assert.IsTrue(Marked(spelling), "SqlServerSchema.Spelling carries no experimental mark.");
        CollectionAssert.AreEqual(
            new[] { nameof(SqlServerSchema.Spelling) },
            exported.Where(type => !Marked(type)).SelectMany(type => type.GetProperties()).Where(Marked).Select(property => property.Name).ToList());
        methods.Remove(spelling.GetMethod!);

        // What a consumer calls shows no type of the marked contract. The two methods a
        // declaration is stored and read by are the contract's own, which the kernel calls.
        foreach (var method in methods.Where(method => method.Name is not ("Write" or "Read")))
        {
            foreach (var type in method.GetParameters().Select(parameter => parameter.ParameterType).Append(method.ReturnType))
                Assert.IsFalse(Marked(type), $"{method.DeclaringType!.Name}.{method.Name} shows {type.Name}, which carries the experimental mark.");
        }
    }

    /// <summary>
    /// The package's findings have ids of its own block, <c>SK3xxx</c> (#44, decided
    /// 2026-12-21). The kernel names no provider and cannot say which package has which block,
    /// so the package holds its own kinds to it here: each kind's <c>DiagnosticId</c> is in the
    /// block, the id a finding carries is that constant, and no two kinds share one.
    /// </summary>
    [TestMethod]
    public void Each_finding_of_the_package_has_an_id_of_its_own_block()
    {
        var kinds = typeof(SchemaKitSqlServerDbContextOptionsBuilderExtensions).Assembly.GetTypes()
            .Where(type => typeof(SchemaDiagnostic).IsAssignableFrom(type) && !type.IsAbstract)
            .ToDictionary(type => type.Name, type => (string)type.GetField("DiagnosticId")!.GetValue(null)!);

        Assert.HasCount(Findings.Length, kinds);
        foreach (var (kind, id) in kinds)
            Assert.IsTrue(System.Text.RegularExpressions.Regex.IsMatch(id, @"\ASK3[0-9]{3}\z"), $"{kind} has the id '{id}', outside SK3xxx.");
        Assert.HasCount(kinds.Count, kinds.Values.Distinct(StringComparer.Ordinal));
    }

    /// <summary>
    /// The package's kinds of findings, written out once (#654). What a row holds is permanent from
    /// 11.0.0: a consumer has the id and the names of the details in a log or a filter, and the kind
    /// and its properties in a pattern. A name that is changed before that is changed here with it.
    /// </summary>
    private static readonly FindingKind[] Findings =
    [
        new("SK3001", "SecondClusteredIndex", "Table Object Holder WayOut", "table object holder wayOut"),
        new("SK3002", "FilterNotTaken", "Table Object Condition Reason WayOut", "table object condition reason wayOut"),
        new("SK3003", "KeyNotTaken", "Table Object Property StoreType Sparse WayOut", "table object property storeType sparse wayOut"),
        new("SK3004", "MemberNotIndexed", "Table Object Column Member WayOut", "table object column member wayOut"),
        new("SK3005", "TextNotCarried", "Table Object Statement Reason WayOut", "table object statement reason wayOut"),
        new("SK3006", "CharacterNotCarried", "Table Object Character WayOut", "table object character wayOut"),
        new("SK3007", "CarriedColumnNotTaken", "Table Object Property StoreType WayOut", "table object property storeType wayOut"),
        new("SK3008", "OptionNotTaken", "Table Object Option Column WayOut", "table object option column wayOut"),
    ];

    [TestMethod]
    public void Every_kind_of_finding_is_the_one_written_out()
        => FindingTable.Holds(typeof(SqlServerIndex).Assembly, "CodoMetis.EFCore.SchemaKit.SqlServer", Findings);
}
