using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.Extensions.DependencyInjection;

namespace CodoMetis.EFCore.SchemaKit.PostgreSQL.Tests.Harness;

/// <summary>
/// A model whose context registers <see cref="SequenceViewContributor" /> beside the package, for
/// an object that needs a sequence of EF Core's (#383).
/// </summary>
public interface ISequenceModel : ITestModel;

/// <summary>The models of an object that needs a sequence (#383).</summary>
public static class SequenceModels
{
    private static void View(ModelBuilder modelBuilder, string? schema)
    {
        modelBuilder.Entity<RoleGrant>().ToTable("role_grants");
        modelBuilder.Model.Declare([new SequenceView { Name = "last_number", Sequence = "numbers", SequenceSchema = schema }]);
    }

    public sealed class Viewed : ISequenceModel
    {
        public static void Build(ModelBuilder modelBuilder)
        {
            modelBuilder.HasSequence<int>("numbers", "sales");
            View(modelBuilder, "sales");
        }
    }

    /// <summary>The sequence of another type: EF Core drops it and creates one under its name.</summary>
    public sealed class ViewedOfAnotherType : ISequenceModel
    {
        public static void Build(ModelBuilder modelBuilder)
        {
            modelBuilder.HasSequence<short>("numbers", "sales");
            View(modelBuilder, "sales");
        }
    }

    public sealed class ViewedInFives : ISequenceModel
    {
        public static void Build(ModelBuilder modelBuilder)
        {
            modelBuilder.HasSequence<int>("numbers", "sales").IncrementsBy(5);
            View(modelBuilder, "sales");
        }
    }

    public sealed class ViewedFromNine : ISequenceModel
    {
        public static void Build(ModelBuilder modelBuilder)
        {
            modelBuilder.HasSequence<int>("numbers", "sales").StartsAt(9);
            View(modelBuilder, "sales");
        }
    }

    public sealed class ViewedInAnotherSchema : ISequenceModel
    {
        public static void Build(ModelBuilder modelBuilder)
        {
            modelBuilder.HasSequence<int>("numbers", "stock");
            View(modelBuilder, "stock");
        }
    }

    /// <summary>The sequence back in the default schema, which Npgsql writes nothing for.</summary>
    public sealed class ViewedInTheDefaultSchema : ISequenceModel
    {
        public static void Build(ModelBuilder modelBuilder)
        {
            modelBuilder.HasSequence<int>("numbers");
            View(modelBuilder, null);
        }
    }

    /// <summary>The same with the schema named, which Npgsql writes.</summary>
    public sealed class ViewedInPublic : ISequenceModel
    {
        public static void Build(ModelBuilder modelBuilder)
        {
            modelBuilder.HasSequence<int>("numbers", "public");
            View(modelBuilder, "public");
        }
    }

    /// <summary>The model leaves the schema unsaid and the view says <c>public</c>: one sequence.</summary>
    public sealed class ViewSaysPublic : ISequenceModel
    {
        public static void Build(ModelBuilder modelBuilder)
        {
            modelBuilder.HasSequence<int>("numbers");
            View(modelBuilder, "public");
        }
    }

    public sealed class ViewSaysPublicOfAnotherType : ISequenceModel
    {
        public static void Build(ModelBuilder modelBuilder)
        {
            modelBuilder.HasSequence<short>("numbers");
            View(modelBuilder, "public");
        }
    }

    /// <summary>The sequence in <c>sales</c> without the view, and in the default schema without it.</summary>
    public sealed class SequenceAlone : ISequenceModel
    {
        public static void Build(ModelBuilder modelBuilder)
        {
            modelBuilder.Entity<RoleGrant>().ToTable("role_grants");
            modelBuilder.HasSequence<int>("numbers", "sales");
        }
    }

    public sealed class SequenceAloneInTheDefaultSchema : ISequenceModel
    {
        public static void Build(ModelBuilder modelBuilder)
        {
            modelBuilder.Entity<RoleGrant>().ToTable("role_grants");
            modelBuilder.HasSequence<int>("numbers");
        }
    }
}

// An object of the model that reads a sequence, written against the public contract alone:
// nothing this repository ships needs one.

/// <summary>A view of a sequence's last value.</summary>
public sealed record SequenceView : ISchemaDeclaration<SequenceView>, IModelSchemaObject
{
    public static string OwnerId => "Test.PgSequenceView";

    public string Owner => OwnerId;

    public string Kind => "view";

    public string? Schema => null;

    public string? Name { get; init; }

    public ValueList<string>? Signature => null;

    public int Epoch { get; init; } = 1;

    public required string Sequence { get; init; }

    /// <summary>The sequence's schema, or null for the one an object without a schema is in.</summary>
    public string? SequenceSchema { get; init; }

    public void Write(SchemaJsonWriter writer)
    {
        writer.String("sequence", Sequence);
        writer.OptionalString("sequenceSchema", SequenceSchema);
    }

    public static SequenceView Read(SchemaDeclarationHeader header, SchemaJsonReader reader)
        => new() { Name = header.Name, Epoch = header.Epoch, Sequence = reader.String("sequence"), SequenceSchema = reader.OptionalString("sequenceSchema") };
}

public sealed record SequenceViewDescriptor(QualifiedName Name, QualifiedName Sequence) : ISchemaDescriptor
{
    public SchemaScope Scope => new SchemaScope.Schema(Name.Schema);

    public ValueList<Dependency> Dependencies
        => [new Dependency.OnBaseObject(new BaseObject(BaseObjectKinds.Sequence, new SchemaScope.Schema(Sequence.Schema), Sequence.Name))];

    public ISchemaDescriptor WithName(QualifiedName name) => this with { Name = name };
}

public sealed class SequenceViewContributor(SchemaContributorDependencies dependencies)
    : ModelSchemaContributor<SequenceView, SequenceViewDescriptor>(dependencies), ICatalogProbe
{
    /// <summary>The sequence the view reads, by the server's own record of what a view depends on.</summary>
    public async Task<IReadOnlyList<CatalogFinding>> ProbeAsync(IReadOnlyList<ISchemaDescriptor> objects, CatalogProbeContext context, CancellationToken cancellationToken)
    {
        List<CatalogFinding> findings = [];
        foreach (var view in objects.Cast<SequenceViewDescriptor>())
        {
            await using var command = context.Connection.CreateCommand();
            command.Transaction = context.Transaction;
            command.CommandText =
                $"""
                SELECT sn.nspname || '.' || s.relname
                FROM pg_catalog.pg_class v
                JOIN pg_catalog.pg_namespace vn ON vn.oid = v.relnamespace
                JOIN pg_catalog.pg_rewrite r ON r.ev_class = v.oid
                JOIN pg_catalog.pg_depend d ON d.classid = 'pg_catalog.pg_rewrite'::pg_catalog.regclass AND d.objid = r.oid AND d.refclassid = 'pg_catalog.pg_class'::pg_catalog.regclass
                JOIN pg_catalog.pg_class s ON s.oid = d.refobjid AND s.relkind = 'S'
                JOIN pg_catalog.pg_namespace sn ON sn.oid = s.relnamespace
                WHERE v.relkind = 'v' AND vn.nspname = '{view.Name.Schema?.Name ?? "public"}' AND v.relname = '{view.Name.Name.Name}'
                LIMIT 1
                """;
            var reads = (string?)await command.ExecuteScalarAsync(cancellationToken);
            var declared = $"{view.Sequence.Schema?.Name ?? "public"}.{view.Sequence.Name.Name}";
            findings.Add(reads is null ? new CatalogFinding.Missing()
                : reads == declared ? new CatalogFinding.Present()
                : new CatalogFinding.Different([new CatalogDifference("sequence", declared, reads)]));
        }

        return findings;
    }

    public override SchemaPlacement Placement => SchemaPlacement.AfterTables(order: 10);

    protected override SequenceViewDescriptor Resolve(SequenceView declaration, SchemaResolver resolver) => new(
        new QualifiedName(resolver.DefaultSchema, resolver.Dialect.Identifier(declaration.Name!)),
        new QualifiedName(declaration.SequenceSchema is { } schema ? resolver.Dialect.Identifier(schema) : null, resolver.Dialect.Identifier(declaration.Sequence)));

    protected override void Create(SequenceViewDescriptor descriptor, SchemaSql sql)
        => sql.Statement($"CREATE VIEW {descriptor.Name} AS SELECT last_value FROM {descriptor.Sequence}");

    protected override void Drop(SequenceViewDescriptor descriptor, SchemaSql sql) => sql.Statement($"DROP VIEW {descriptor.Name}");

    // The model says another sequence, by its schema too: nothing here tells a sequence that moved
    // from another one, so the view is built again. That is a rebuild the server did not need.
    protected override SchemaChange Plan(SequenceViewDescriptor from, SequenceViewDescriptor to, SchemaSql sql) => new SchemaChange.Rebuild();

    // As measured on PostgreSQL 16 and 18 (SequenceDependencyLiveTests): a drop is refused while
    // the view is there (2BP01), a move is followed, an alteration and a restart leave it alone.
    protected override Impact ImpactOf(SequenceViewDescriptor descriptor, BaseChange change) => change switch
    {
        BaseChange.BaseObjectChanged { To: null }                                      => new Impact.RebuildAround(),
        BaseChange.BaseObjectChanged { To: { } to } moved when !to.Equals(moved.From) => new Impact.Follows(),
        _                                                                              => new Impact.Unaffected(),
    };

    protected override IEnumerable<NameClaim> Claims(SequenceViewDescriptor descriptor)
        => [new NameClaim(PgNameKinds.Relation, new SchemaScope.Schema(descriptor.Name.Schema), descriptor.Name.Name)];

    protected override IEnumerable<SchemaDiagnostic> Check(SchemaCheck<SequenceView, SequenceViewDescriptor> model) => [];
}

/// <summary>Registers <see cref="SequenceViewContributor" />, as a package for the view would.</summary>
internal sealed class SequenceViewExtension : IDbContextOptionsExtension
{
    public DbContextOptionsExtensionInfo Info => field ??= new ExtensionInfo(this);

    public void ApplyServices(IServiceCollection services) => services.AddSchemaContributor<SequenceViewContributor>();

    public void Validate(IDbContextOptions options)
    {
    }

    private sealed class ExtensionInfo(IDbContextOptionsExtension extension) : DbContextOptionsExtensionInfo(extension)
    {
        public override bool IsDatabaseProvider => false;

        public override string LogFragment => "";

        public override int GetServiceProviderHashCode() => 0;

        public override bool ShouldUseSameServiceProvider(DbContextOptionsExtensionInfo other) => other is ExtensionInfo;

        public override void PopulateDebugInfo(IDictionary<string, string> debugInfo) => debugInfo["Test:PgSequenceView"] = "1";
    }
}
