using System.Reflection;
using System.Xml.Linq;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.EntityFrameworkCore;

namespace CodoMetis.EFCore.SchemaKit.PostgreSQL.Tests.Documentation;

/// <summary>
/// The package <c>docs/write-your-own-package.md</c> builds up (#628): every C# sample of the page
/// as one assembly, compiled as the page's own project file says, and loaded, so that what the page
/// says of its contributor is asked of the contributor.
/// </summary>
/// <remarks>
/// <para>
/// The samples are written against the contract other packages implement, which is marked
/// experimental. What opens it here is the <c>NoWarn</c> of the project file the page shows and
/// nothing else: with that line gone from the page, no sample of it compiles. No other page is
/// compiled this way, so a sample of one that needs the contract fails as it would for its reader.
/// </para>
/// <para>
/// A sample with a type declaration, and the one with the usings, is a file of the project. Any
/// other is statements of an application that uses the package, in the method
/// <see cref="DocumentationSampleTests" /> gives every page's statements.
/// </para>
/// </remarks>
internal static class PackageOfThePage
{
    public const string Page = "docs/write-your-own-package.md";

    /// <summary>
    /// Contexts of the tests' own over the page's contributor: the model of the page and what
    /// becomes of it. In the page's assembly, since its types are nowhere else.
    /// </summary>
    private const string Models = """
        using Microsoft.EntityFrameworkCore.Diagnostics;
        using Microsoft.EntityFrameworkCore.Metadata.Builders;

        public interface IVariant
        {
            static abstract void Build(ModelBuilder modelBuilder);
        }

        public sealed class VariantContext<T>(DbContextOptions<VariantContext<T>> options) : DbContext(options) where T : IVariant
        {
            protected override void OnModelCreating(ModelBuilder modelBuilder) => T.Build(modelBuilder);
        }

        public static class Variants
        {
            public static DbContext Of(string variant, string connection)
                => variant == "Page"
                    ? new CatalogContext(Options<CatalogContext>(connection))
                    : (DbContext)typeof(Variants).GetMethod(nameof(Make))!.MakeGenericMethod(typeof(Variants).Assembly.GetType(variant)!).Invoke(null, [connection])!;

            public static DbContext Make<T>(string connection) where T : IVariant => new VariantContext<T>(Options<VariantContext<T>>(connection));

            private static DbContextOptions<TContext> Options<TContext>(string connection) where TContext : DbContext
                => new DbContextOptionsBuilder<TContext>()
                    .ConfigureWarnings(w => w.Ignore(CoreEventId.ManyServiceProvidersCreatedWarning))
                    .UseNpgsql(connection, o => o.UseSchemaKitBloom())
                    .Options;

            public static EntityTypeBuilder<Product> Products(ModelBuilder modelBuilder, bool index = true, string? name = null, int length = 96, bool concurrently = false)
            {
                var products = modelBuilder.Entity<Product>().ToTable("products");
                return index
                    ? products.DeclarePostgres(pg => [pg.Bloom([x => x.Brand, x => x.Color, x => x.Size], where: x => x.RetiredOn == null, length: length, concurrently: concurrently, name: name)])
                    : products;
            }
        }

        public sealed class WithoutTheIndex : IVariant { public static void Build(ModelBuilder modelBuilder) => Variants.Products(modelBuilder, index: false); }

        public sealed class AnotherName : IVariant { public static void Build(ModelBuilder modelBuilder) => Variants.Products(modelBuilder, name: "ix_catalog"); }

        public sealed class AnotherLength : IVariant { public static void Build(ModelBuilder modelBuilder) => Variants.Products(modelBuilder, length: 160); }

        public sealed class BuiltConcurrently : IVariant { public static void Build(ModelBuilder modelBuilder) => Variants.Products(modelBuilder, concurrently: true); }

        public sealed class RenamedColumns : IVariant
        {
            public static void Build(ModelBuilder modelBuilder)
            {
                var products = Variants.Products(modelBuilder);
                products.Property(x => x.Brand).HasColumnName("Maker");
                products.Property(x => x.RetiredOn).HasColumnName("GoneOn");
            }
        }

        public sealed class RenamedTable : IVariant { public static void Build(ModelBuilder modelBuilder) => Variants.Products(modelBuilder).ToTable("articles"); }

        public sealed class MovedTable : IVariant { public static void Build(ModelBuilder modelBuilder) => Variants.Products(modelBuilder).ToTable("products", "shop"); }

        public sealed class MovedTableAndAnotherName : IVariant { public static void Build(ModelBuilder modelBuilder) => Variants.Products(modelBuilder, name: "ix_catalog").ToTable("products", "shop"); }

        public sealed class MovedTableWithoutTheIndex : IVariant { public static void Build(ModelBuilder modelBuilder) => Variants.Products(modelBuilder, index: false).ToTable("products", "shop"); }

        public sealed class AnotherTypeOfAKey : IVariant { public static void Build(ModelBuilder modelBuilder) => Variants.Products(modelBuilder).Property(x => x.Size).HasConversion<string>(); }

        public sealed class AnotherDefaultOfAKey : IVariant { public static void Build(ModelBuilder modelBuilder) => Variants.Products(modelBuilder).Property(x => x.Color).HasDefaultValue("blue"); }

        public sealed class AnotherTypeInTheCondition : IVariant { public static void Build(ModelBuilder modelBuilder) => Variants.Products(modelBuilder).Property(x => x.RetiredOn).HasColumnType("timestamp without time zone")
            .HasConversion(new Microsoft.EntityFrameworkCore.Storage.ValueConversion.ValueConverter<DateOnly, DateTime>(day => day.ToDateTime(TimeOnly.MinValue), time => DateOnly.FromDateTime(time))); }

        public sealed class WithoutAKeysColumn : IVariant
        {
            public static void Build(ModelBuilder modelBuilder)
            {
                Variants.Products(modelBuilder, index: false).Ignore(x => x.Color);
                modelBuilder.Entity<Product>().DeclarePostgres(pg => [pg.Bloom([x => x.Brand, x => x.Size], where: x => x.RetiredOn == null, length: 96)]);
            }
        }

        public sealed class ATypeBloomDoesNotTake : IVariant { public static void Build(ModelBuilder modelBuilder) => Variants.Products(modelBuilder).Property(x => x.Size).HasColumnType("bigint").HasConversion<long>(); }

        public sealed class UnderANameOfEfCores : IVariant
        {
            public static void Build(ModelBuilder modelBuilder)
                => Variants.Products(modelBuilder, name: "ix_catalog").HasIndex(x => x.Brand).HasDatabaseName("ix_catalog");
        }

        public sealed class ByHand : IVariant
        {
            public static void Build(ModelBuilder modelBuilder)
                => Variants.Products(modelBuilder, index: false).DeclarePostgres(pg => [pg.Bloom([x => x.Brand], where: x => Sql.Raw<bool>("\"RetiredOn\" IS NULL"), name: "ix_catalog")]);
        }

        public sealed class ByHandOverARenamedColumn : IVariant
        {
            public static void Build(ModelBuilder modelBuilder)
            {
                Variants.Products(modelBuilder, index: false).DeclarePostgres(pg => [pg.Bloom([x => x.Brand], where: x => Sql.Raw<bool>("\"GoneOn\" IS NULL"), name: "ix_catalog")]);
                modelBuilder.Entity<Product>().Property(x => x.RetiredOn).HasColumnName("GoneOn");
            }
        }
        """;

    private static readonly Lazy<Assembly> Package = new(Load);

    public static bool Has(Markdown.CodeBlock sample) => Markdown.Relative(sample.File) == Page;

    public static IReadOnlyList<Markdown.CodeBlock> Samples { get; } =
        [.. Markdown.CodeBlocks(Path.Combine(Markdown.Root, Page)).Where(block => block.Info == "csharp")];

    /// <summary>The project file the page shows.</summary>
    public static XElement Project { get; } =
        XElement.Parse(Markdown.CodeBlocks(Path.Combine(Markdown.Root, Page)).Single(block => block.Info == "xml").Code);

    /// <summary>The diagnostics the page's project file suppresses, as MSBuild hands them to the compiler.</summary>
    public static IReadOnlyList<string> NoWarn { get; } =
        [.. Project.Descendants("NoWarn").SelectMany(noWarn => noWarn.Value.Split(';', ',')).Select(id => id.Trim()).Where(id => id.Length > 0 && id != "$(NoWarn)")];

    /// <summary>A context of the page's assembly: the page's own, <c>Page</c>, or one of the tests' variants of it.</summary>
    public static DbContext Context(string variant, string? connection = null)
        => (DbContext)Package.Value.GetType("Variants")!.GetMethod("Of")!.Invoke(null, [variant, connection ?? Harness.Contexts.Offline])!;

    /// <summary>What the compiler has to say of these samples, compiled together.</summary>
    public static IReadOnlyList<Diagnostic> Diagnostics(IEnumerable<Markdown.CodeBlock> samples, IEnumerable<string> noWarn)
        => [.. Compile(samples, noWarn, []).GetDiagnostics().Where(IsReported)];

    // Warnings too: a package is built with what its author sees. CS8509 is left out because the
    // compiler of this test project, Roslyn 5.9, does not see that a switch over a closed record of
    // another assembly is whole. GuideProbeTests, in SchemaKit.ApiProbes, compile the same samples
    // with the SDK's own compiler, where it is reported, and take each case out of ImpactOf.
    private static bool IsReported(Diagnostic diagnostic) => diagnostic.Severity >= DiagnosticSeverity.Warning && diagnostic.Id != "CS8509";

    private static CSharpCompilation Compile(IEnumerable<Markdown.CodeBlock> samples, IEnumerable<string> noWarn, IEnumerable<string> given)
    {
        var parse = new CSharpParseOptions(LanguageVersion.Latest);
        List<SyntaxTree> files = [CSharpSyntaxTree.ParseText(DocumentationSampleTests.ImplicitUsings, parse, path: "ImplicitUsings.cs")];

        foreach (var (at, sample) in samples.Index())
            files.Add(CSharpSyntaxTree.ParseText(
                IsAFile(sample.Code) ? sample.Code : DocumentationSampleTests.Statements($"Sample{at}", sample.Code),
                parse, path: sample.ToString()));

        files.AddRange(given.Select(source => CSharpSyntaxTree.ParseText(source, parse, path: "Models.cs")));

        return CSharpCompilation.Create(
            $"PackageOfThePage_{Guid.NewGuid():N}",
            files,
            DocumentationSampleTests.References(),
            new CSharpCompilationOptions(
                OutputKind.DynamicallyLinkedLibrary,
                nullableContextOptions: NullableContextOptions.Enable,
                // CS1701 and CS1702 are off in every project of the SDK's.
                specificDiagnosticOptions: noWarn.Append("CS1701").Append("CS1702").Select(id => KeyValuePair.Create(id, ReportDiagnostic.Suppress))));
    }

    private static bool IsAFile(string code) => DocumentationSampleTests.DeclaresAType(code) || code.StartsWith("global using ", StringComparison.Ordinal);

    private static Assembly Load()
    {
        using var stream = new MemoryStream();
        var emitted = Compile(Samples, NoWarn, [Models]).Emit(stream);
        Assert.IsTrue(emitted.Success, string.Join("\n", emitted.Diagnostics.Where(IsReported)));
        return Assembly.Load(stream.ToArray());
    }
}
