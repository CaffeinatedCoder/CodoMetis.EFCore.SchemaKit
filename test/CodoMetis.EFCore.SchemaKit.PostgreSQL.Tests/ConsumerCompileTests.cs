using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;

namespace CodoMetis.EFCore.SchemaKit.PostgreSQL.Tests;

/// <summary>
/// A consumer's code, compiled against the shipped assemblies with nothing suppressed. Every other
/// test here is in a project that opts into the experimental contributor contract (<c>SK9001</c>),
/// so none of them would notice a feature that asks a consumer for the same.
/// </summary>
[TestClass]
public sealed class ConsumerCompileTests
{
    private const string Model = """
        using System;
        using System.Collections.Generic;
        using System.Linq;
        using Microsoft.EntityFrameworkCore;
        using NpgsqlTypes;
        using CodoMetis.EFCore.SchemaKit;
        using CodoMetis.EFCore.SchemaKit.PostgreSQL;

        public interface IWithdrawable { DateOnly? RevokedOn { get; } }

        public sealed class Grant : IWithdrawable
        {
            public int Id { get; set; }
            public int GranteeId { get; set; }
            public NpgsqlRange<DateOnly> Period { get; set; }
            public DateOnly? RevokedOn { get; set; }
        }

        public sealed class Roster
        {
            public int Id { get; set; }
            public int WorkerId { get; set; }
            public NpgsqlRange<DateOnly>[] Shifts { get; set; } = [];
            public List<NpgsqlRange<DateOnly>> Leave { get; set; } = [];
            public int[] Tags { get; set; } = [];
            public List<int> Codes { get; set; } = [];
        }

        public static class Grants
        {
            private static readonly PgSchema<Grant> Pg = PgSchema.For<Grant>();

            public static readonly PgDeclaration<Grant, PgExclusion.Gist> NoOverlap = Pg.Exclusion(
                Pg.Equal(x => x.GranteeId).Overlaps(x => x.Period),
                deferral: Deferral.InitiallyDeferred,
                name: "ex_grant");

            // A condition as a convention or another package holds it, with no entity type.
            public static readonly Predicate NotRevoked = PgSchema.Where<IWithdrawable>(x => x.RevokedOn == null).Predicate;
        }
        """;

    /// <summary>The design's own examples: a configuration, a value kept in a field, the read model, and a convention that amends.</summary>
    private const string Consumer = """
        public sealed class Context(DbContextOptions<Context> options) : DbContext(options)
        {
            public static DbContextOptions<Context> Options(string connection)
                => new DbContextOptionsBuilder<Context>().UseNpgsql(connection, o => o.UseSchemaKit()).Options;

            protected override void OnModelCreating(ModelBuilder modelBuilder)
            {
                modelBuilder.SuppressExtensionCreation();

                modelBuilder.Entity<Grant>().DeclarePostgres(pg =>
                [
                    Grants.NoOverlap,
                    pg.Exclusion(pg.Overlaps(x => x.Period).WithUncheckedOperator(x => x.GranteeId, "<>"), where: x => x.RevokedOn == null),

                    // The elements begun with an operator of one's own, alone and before another element (#257).
                    pg.Exclusion(pg.WithUncheckedOperator(x => x.Period, "-|-"), name: "ex_adjacent"),
                    pg.Exclusion(pg.WithUncheckedOperator(x => x.Period, "&&").Equal(x => x.GranteeId), name: "ex_range_first"),

                    // One range under SP-GiST (#347).
                    pg.SpGistExclusion(x => x.Period, where: x => x.RevokedOn == null, name: "ex_sp").AndWhere(x => x.GranteeId > 0),

                    // SQL of the consumer's own, in a key, an element and a condition (#220).
                    pg.Exclusion(
                        pg.Overlaps(x => x.Period).WithUncheckedOperator(x => Sql.Raw<int>("abs({GranteeId})"), "="),
                        where: x => x.GranteeId > 0 && Sql.Raw<bool>("{RevokedOn} IS NULL"),
                        name: "ex_by_hand"),
                    pg.BTree(x => Sql.Raw<string>("lower(note)"), where: x => Sql.Raw<bool>("{RevokedOn} IS NULL")),

                    // A condition added on what the factory hands out: a lambda, a typed one (#385), and a bare Predicate (#457).
                    pg.BTree(x => x.GranteeId, name: "ix_grantee").AndWhere(x => x.RevokedOn == null),
                    pg.Exclusion(pg.Overlaps(x => x.Period), name: "ex_open").AndWhere(PgSchema.Where<IWithdrawable>(x => x.RevokedOn == null)),
                    pg.BTree(x => x.Id, where: x => x.GranteeId > 0, name: "ix_held").AndWhereUnchecked(Grants.NotRevoked),
                    pg.Exclusion(pg.Equal(x => x.GranteeId).Overlaps(x => x.Period), where: x => x.GranteeId > 0, name: "ex_held").AndWhereUnchecked(Grants.NotRevoked),
                ]);

                var notRevoked = PgSchema.Where<IWithdrawable>(x => x.RevokedOn == null);

                foreach (var entity in modelBuilder.Model.GetEntityTypes().Where(e => e.ClrType.IsAssignableTo(typeof(IWithdrawable))))
                {
                    var changed = entity.Redeclare<PgExclusion>(constraint => constraint.AndWhereUnchecked(notRevoked.Predicate));

                    foreach (var constraint in entity.GetDeclarations<PgExclusion>())
                    {
                        var where = constraint.Where?.Template;
                        var named = constraint with { Name = constraint.Name ?? "ex_default" };

                        if (constraint is PgExclusion.Gist gist)
                        {
                            foreach (var element in gist.Elements)
                            {
                                var column = element.Target is KeyTarget.Column target ? target.Path : null;
                                var op = element.Operator == ExclusionOperator.Overlaps;
                            }
                        }
                    }

                    var found = entity.FindDeclaration<PgExclusion>("ex_grant");

                    // The class named, as a call without the extension syntax names it. A mark on
                    // the class reaches only this form: the compiler reports a marked type where
                    // it is written, and an extension call does not write it.
                    var again = SchemaDeclarationExtensions.GetDeclarations<PgExclusion>(entity);
                }
            }
        }
        """;

    /// <summary>A startup check as a consumer writes it: the report read, each finding by its case, with nothing named that is the contract's.</summary>
    private const string Verifies = """
        public static class Startup
        {
            public static async Task<string> Check(Context context, CancellationToken cancellationToken)
            {
                SchemaVerificationReport report = await context.Database.VerifySchemaKitAsync(cancellationToken);
                if (report.IsClean) return "clean";

                // A health check that must not write: what reading alone cannot say is unverifiable.
                var readOnly = await context.Database.VerifySchemaKitAsync(new SchemaVerificationOptions { ReadOnly = true }, cancellationToken);

                var lines = new List<string>();
                foreach (VerifiedObject verified in report.NotPresent)
                {
                    lines.Add(verified.Finding switch
                    {
                        CatalogFinding.Present                   => $"{verified.Name} is there",
                        CatalogFinding.Missing                   => $"{verified.Owner} {verified.Kind} '{verified.Name}' of {verified.EntityType} is not on {verified.Table}",
                        CatalogFinding.Different different       => string.Join("; ", different.Facets.Select(facet => $"{facet.Facet}: {facet.Declared} declared, {facet.Found} found")),
                        CatalogFinding.Unverifiable unverifiable => unverifiable.Reason,
                    });
                }

                return string.Join("\n", lines) + report + readOnly;
            }
        }
        """;

    /// <summary>What only a contributor's package does: reading the catalog for the verifier.</summary>
    private const string ImplementsAProbe = """
        public sealed class Probe : ICatalogProbe
        {
            public Task<IReadOnlyList<CatalogFinding>> ProbeAsync(IReadOnlyList<ISchemaDescriptor> objects, CatalogProbeContext context, CancellationToken cancellationToken)
                => throw new NotSupportedException();
        }
        """;

    /// <summary>What only a contributor's package does: declaring through the kernel's own method.</summary>
    private const string CallsDeclare = """
        public static class Contributor
        {
            public static void Apply(ModelBuilder modelBuilder) => modelBuilder.Entity<Grant>().Metadata.Declare([Grants.NoOverlap.Declaration]);
        }
        """;

    /// <summary>What only a package does: having a lambda spelled through the kernel's own factories, here with this package's spelling.</summary>
    private const string CallsTheKernelsFactories = """
        public static class Spelled
        {
            public static readonly Predicate NotRevoked = Predicate.Of<IWithdrawable>(x => x.RevokedOn == null, PgSchema.Spelling);
        }
        """;

    /// <summary>A declaration of <c>&amp;&amp;</c> over the operands of <c>Roster</c>, first and after an equality.</summary>
    private static string OverlapsOver(string property) => $$"""
        using Microsoft.EntityFrameworkCore;
        using CodoMetis.EFCore.SchemaKit.PostgreSQL;

        public static class Rosters
        {
            public static void Apply(ModelBuilder modelBuilder) => modelBuilder.Entity<Roster>().DeclarePostgres(pg =>
            [
                pg.Exclusion(pg.Overlaps(x => x.{{property}}), name: "ex_first"),
                pg.Exclusion(pg.Equal(x => x.WorkerId).Overlaps(x => x.{{property}}), name: "ex_second"),
                pg.Exclusion(pg.Equal(x => x.WorkerId).Overlaps(x => x.Shifts).Overlaps(x => x.{{property}}), name: "ex_third"),
            ]);
        }
        """;

    internal static List<Diagnostic> Compile(params string[] sources) => Compile([], sources);

    /// <summary>The same, with the warnings named made errors, as a consumer that builds with warnings as errors has them.</summary>
    internal static List<Diagnostic> Compile(IReadOnlyCollection<string> warningsAsErrors, params string[] sources)
        => CompileBeside([], warningsAsErrors, sources);

    /// <summary>The same for a consumer that references more than this package: the assemblies named, beside the shipped ones.</summary>
    internal static List<Diagnostic> CompileBeside(IReadOnlyCollection<string> assemblies, IReadOnlyCollection<string> warningsAsErrors, params string[] sources)
    {
        var references = ((string)AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES")!).Split(Path.PathSeparator)
            .Concat(AppDomain.CurrentDomain.GetAssemblies().Where(a => !a.IsDynamic && a.Location.Length > 0).Select(a => a.Location))
            // The shipped assemblies and what they are built on; nothing of this test project.
            .Append(typeof(PgExclusion).Assembly.Location)
            .Append(typeof(KeyTarget).Assembly.Location)
            .Append(typeof(NpgsqlTypes.NpgsqlRange<>).Assembly.Location)
            .Append(typeof(Microsoft.EntityFrameworkCore.NpgsqlDbContextOptionsBuilderExtensions).Assembly.Location)
            .Concat(assemblies)
            .Where(path => !path.EndsWith("CodoMetis.EFCore.SchemaKit.PostgreSQL.Tests.dll", StringComparison.Ordinal))
            .Distinct()
            .Select(path => (MetadataReference)MetadataReference.CreateFromFile(path));

        return [.. CSharpCompilation.Create(
                $"Consumer_{Guid.NewGuid():N}",
                sources.Select(source => CSharpSyntaxTree.ParseText(source)),
                references,
                new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary, nullableContextOptions: NullableContextOptions.Enable)
                    .WithSpecificDiagnosticOptions(warningsAsErrors.ToDictionary(id => id, _ => ReportDiagnostic.Error)))
            .GetDiagnostics()
            .Where(d => d.Severity == DiagnosticSeverity.Error || d.Id.StartsWith("SK", StringComparison.Ordinal))];
    }

    [TestMethod]
    public void A_consumers_declarations_read_model_and_convention_compile_without_an_opt_in()
    {
        var diagnostics = Compile(Model, "using System.Linq; using Microsoft.EntityFrameworkCore; using CodoMetis.EFCore.SchemaKit; using CodoMetis.EFCore.SchemaKit.PostgreSQL;\n" + Consumer);

        Assert.AreEqual(0, diagnostics.Count, string.Join("\n", diagnostics));
    }

    private const string Usings =
        "using System; using System.Collections.Generic; using System.Linq; using System.Threading; using System.Threading.Tasks; " +
        "using Microsoft.EntityFrameworkCore; using CodoMetis.EFCore.SchemaKit; using CodoMetis.EFCore.SchemaKit.PostgreSQL;\n";

    /// <summary>
    /// The verifier is a consumer's to call and its report a consumer's to read (#30): the call,
    /// the report, each case of the finding and what a difference holds compile with no opt-in.
    /// The switch has no default arm, so a case the union does not have, or one it has more,
    /// is an error here.
    /// </summary>
    [TestMethod]
    public void A_consumers_startup_check_compiles_without_an_opt_in()
    {
        var diagnostics = Compile(Model, Usings + Consumer, Usings + Verifies);

        Assert.AreEqual(0, diagnostics.Count, string.Join("\n", diagnostics));
    }

    private const string ReadsFindings = """
        public static class Findings
        {
            public static string Of(SchemaDiagnostic finding) => finding switch
            {
                SchemaDiagnostic.NoSingleTable split          => string.Join(", ", split.Tables),
                SchemaDiagnostic.JsonMemberTypeNotKept member => $"{member.Property} is {member.StoreType}, read by {string.Join(", ", member.UsedBy)}",
                JsonMemberNotImmutable member                 => $"{member.Table} {member.Object} {member.Property} {member.WayOut}",
                JsonMemberReadAsNull(var table, var declared, var column, var member, var name, var wayOut) => table + declared + column + member + name + wayOut,
                OperatorClassNotTaken key                     => $"{key.Table} {key.Object} {key.Property} {key.OperatorClass}",
                IncludedMember member                         => $"{member.Table} {member.Object} {member.Property}",
                KeyNotTaken { Sparse: true } key              => $"{key.Table} {key.Object} {key.StoreType}",
                FilterNotTaken filter                         => $"{filter.Object} {filter.Reason} {filter.WayOut}",
                MemberNotIndexed member                       => $"{member.Table} {member.Object} {member.Column} {member.Member}",
                TextNotCarried text                           => $"{text.Table} {text.Object} {text.Statement} {text.Reason}",
                _                                             => $"{finding.Id} {finding.Details["object"]} {finding.Message}",
            };
        }
        """;

    /// <summary>What a consumer reads of a finding asks for no opt-in, though the base type has one member that is the contract's (#652).</summary>
    [TestMethod]
    public void A_consumers_reading_of_the_findings_compiles_without_an_opt_in()
    {
        var diagnostics = CompileBeside([typeof(SqlServer.SqlServerIndex).Assembly.Location], [], Usings + "using CodoMetis.EFCore.SchemaKit.SqlServer;\n" + ReadsFindings);

        Assert.AreEqual(0, diagnostics.Count, string.Join("\n", diagnostics));
    }

    /// <summary>The probe behind it is the contract's: a class that implements it is asked for the opt-in, for each type of the contract it names.</summary>
    [TestMethod]
    public void A_catalog_probe_asks_for_the_opt_in()
    {
        var diagnostics = Compile(Model, Usings + ImplementsAProbe);

        Assert.IsTrue(diagnostics.Count >= 1, "Nothing was reported.");
        Assert.IsTrue(diagnostics.All(d => d.Id == "SK9001"), string.Join("\n", diagnostics));
    }

    /// <summary>
    /// The premise of the test above: the compilation does report the mark where it is. Without
    /// this, a compiler that reported no experimental diagnostic at all would pass it.
    /// </summary>
    [TestMethod]
    public void The_kernels_own_Declare_asks_for_the_opt_in()
    {
        var diagnostics = Compile(Model, "using Microsoft.EntityFrameworkCore; using CodoMetis.EFCore.SchemaKit;\n" + CallsDeclare);

        Assert.AreEqual(1, diagnostics.Count, string.Join("\n", diagnostics));
        Assert.AreEqual("SK9001", diagnostics[0].Id);
    }

    /// <summary>
    /// A lambda is spelled for one provider, by that provider's package (#132). A consumer who
    /// reaches for the kernel's factory is told so by the compiler, twice: for the method and for
    /// the spelling it has to name. The provider's own factory, in the first test, asks nothing.
    /// </summary>
    [TestMethod]
    public void The_kernels_lambda_factories_ask_for_the_opt_in()
    {
        var diagnostics = Compile(Model, "using CodoMetis.EFCore.SchemaKit;\nusing CodoMetis.EFCore.SchemaKit.PostgreSQL;\n" + CallsTheKernelsFactories);

        Assert.IsTrue(diagnostics.Count >= 2, string.Join("\n", diagnostics));
        Assert.IsTrue(diagnostics.All(d => d.Id == "SK9001"), string.Join("\n", diagnostics));
    }

    /// <summary>
    /// A multirange is an array or a list of ranges on the CLR side, and <c>Overlaps</c> takes
    /// both, first and after another element.
    /// </summary>
    [TestMethod]
    [DataRow("Shifts"), DataRow("Leave")]
    public void Overlaps_over_a_multirange_compiles(string property)
    {
        var diagnostics = Compile(Model, OverlapsOver(property));

        Assert.AreEqual(0, diagnostics.Count, string.Join("\n", diagnostics));
    }

    /// <summary>
    /// A plain array or list has no GiST operator class, and PostgreSQL refuses the constraint at
    /// apply (42704, #104). So it does not compile, in any of the three places an element is added.
    /// </summary>
    [TestMethod]
    [DataRow("Tags"), DataRow("Codes")]
    public void Overlaps_over_a_plain_array_does_not_compile(string property)
    {
        var diagnostics = Compile(Model, OverlapsOver(property));

        Assert.AreEqual(3, diagnostics.Count, string.Join("\n", diagnostics));
        Assert.IsTrue(diagnostics.All(d => d.Id == "CS0411"), string.Join("\n", diagnostics));
    }
}
