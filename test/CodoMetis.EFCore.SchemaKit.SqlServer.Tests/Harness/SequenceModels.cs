using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.Extensions.DependencyInjection;

namespace CodoMetis.EFCore.SchemaKit.SqlServer.Tests.Harness;

// An object of a table that needs one of EF Core's sequences (#383), written against the public
// contract alone: a default that draws the next number. SQL Server takes no sequence in a view, so
// a default is what holds one there. Nothing this repository ships needs a sequence.

/// <summary>A default constraint that draws a column's value from a sequence.</summary>
public sealed record DrawnNumber : ISchemaDeclaration<DrawnNumber>
{
    public static string OwnerId => "Test.DrawnNumber";

    public string Owner => OwnerId;

    public string Kind => "default";

    public string? Name { get; init; }

    public int Epoch { get; init; } = 1;

    /// <summary>The property's path.</summary>
    public required string Column { get; init; }

    public required string Sequence { get; init; }

    /// <summary>The sequence's schema, or null for the one an object without a schema is in.</summary>
    public string? SequenceSchema { get; init; }

    public void Write(SchemaJsonWriter writer)
    {
        writer.String("column", Column);
        writer.String("sequence", Sequence);
        writer.OptionalString("sequenceSchema", SequenceSchema);
    }

    public static DrawnNumber Read(SchemaDeclarationHeader header, SchemaJsonReader reader) => new()
    {
        Name = header.Name, Epoch = header.Epoch,
        Column = reader.String("column"), Sequence = reader.String("sequence"), SequenceSchema = reader.OptionalString("sequenceSchema"),
    };
}

public sealed record DrawnNumberDescriptor(TableRef Table, QualifiedName Name, SqlFragment Column, QualifiedName Sequence) : ISchemaDescriptor
{
    public SchemaScope Scope => new SchemaScope.Table(Table);

    public ValueList<Dependency> Dependencies
        => [.. Column.Dependencies, new Dependency.OnBaseObject(new BaseObject(BaseObjectKinds.Sequence, new SchemaScope.Schema(Sequence.Schema), Sequence.Name))];

    public ISchemaDescriptor WithName(QualifiedName name) => this with { Name = name };
}

public sealed class DrawnNumberContributor(SchemaContributorDependencies dependencies)
    : SchemaContributor<DrawnNumber, DrawnNumberDescriptor>(dependencies)
{
    /// <summary>An answer in place of the measured one, for the tests that show what the measured one is for.</summary>
    public static Func<BaseChange, Impact?>? ImpactOverride { get; set; }

    public override SchemaPlacement Placement => SchemaPlacement.AfterTables(order: 10);

    protected override DrawnNumberDescriptor Resolve(DrawnNumber declaration, TableResolver resolver) => new(
        resolver.Table,
        new QualifiedName(null, resolver.Name(declaration.Name, "DF", [resolver.Column(declaration.Column)])),
        resolver.Column(declaration.Column),
        new QualifiedName(declaration.SequenceSchema is { } schema ? resolver.Dialect.Identifier(schema) : null, resolver.Dialect.Identifier(declaration.Sequence)));

    protected override void Create(DrawnNumberDescriptor descriptor, SchemaSql sql)
        => sql.Statement($"ALTER TABLE {descriptor.Table} ADD CONSTRAINT {descriptor.Name.Name} DEFAULT (NEXT VALUE FOR {descriptor.Sequence}) FOR {descriptor.Column}");

    protected override void Drop(DrawnNumberDescriptor descriptor, SchemaSql sql)
        => sql.Statement($"ALTER TABLE {descriptor.Table} DROP CONSTRAINT {descriptor.Name.Name}");

    protected override SchemaChange Plan(DrawnNumberDescriptor from, DrawnNumberDescriptor to, SchemaSql sql) => new SchemaChange.Rebuild();

    // As measured on SQL Server 2022 (SequenceDependencyLiveTests): a drop is refused while the
    // default is there (Msg 3729) and so is a move (Msg 15348); an alteration and a restart are
    // taken, and the default goes on drawing from the sequence.
    protected override Impact ImpactOf(DrawnNumberDescriptor descriptor, BaseChange change) => ImpactOverride?.Invoke(change) ?? change switch
    {
        BaseChange.BaseObjectChanged changed                => changed.From.Equals(changed.To) ? new Impact.Unaffected() : new Impact.RebuildAround(),
        BaseChange.TableRenamed or BaseChange.ColumnRenamed => new Impact.Follows(),
        BaseChange.TableDropped or BaseChange.TableRebuilt  => new Impact.Lost(),
        _                                                   => new Impact.RebuildAround(),
    };

    protected override IEnumerable<NameClaim> Claims(DrawnNumberDescriptor descriptor)
        => [new NameClaim(SqlServerNameKinds.SchemaObject, new SchemaScope.Schema(descriptor.Table.Schema), descriptor.Name.Name)];

    protected override IEnumerable<SchemaDiagnostic> Check(SchemaCheck<DrawnNumber, DrawnNumberDescriptor> model) => [];
}

public sealed class Ticketed
{
    public int Id { get; set; }
    public int Number { get; set; }
}

/// <summary>The models of an object that needs a sequence (#383).</summary>
public static class SequenceModels
{
    private static void Tickets(ModelBuilder modelBuilder, string? schema)
        => modelBuilder.Entity<Ticketed>().ToTable("Tickets").Metadata
            .Declare([new DrawnNumber { Name = "DF_Tickets_Number", Column = nameof(Ticketed.Number), Sequence = "Numbers", SequenceSchema = schema }]);

    public sealed class Drawn : ITestModel
    {
        public static void Build(ModelBuilder modelBuilder)
        {
            modelBuilder.HasSequence<int>("Numbers", "sales");
            Tickets(modelBuilder, "sales");
        }
    }

    /// <summary>The sequence of another type: EF Core drops it and creates one under its name.</summary>
    public sealed class DrawnFromAnotherType : ITestModel
    {
        public static void Build(ModelBuilder modelBuilder)
        {
            modelBuilder.HasSequence<short>("Numbers", "sales").StartsAt(100);
            Tickets(modelBuilder, "sales");
        }
    }

    public sealed class DrawnInFives : ITestModel
    {
        public static void Build(ModelBuilder modelBuilder)
        {
            modelBuilder.HasSequence<int>("Numbers", "sales").IncrementsBy(5);
            Tickets(modelBuilder, "sales");
        }
    }

    public sealed class DrawnFromNine : ITestModel
    {
        public static void Build(ModelBuilder modelBuilder)
        {
            modelBuilder.HasSequence<int>("Numbers", "sales").StartsAt(9);
            Tickets(modelBuilder, "sales");
        }
    }

    public sealed class DrawnFromAnotherSchema : ITestModel
    {
        public static void Build(ModelBuilder modelBuilder)
        {
            modelBuilder.HasSequence<int>("Numbers", "stock");
            Tickets(modelBuilder, "stock");
        }
    }

    /// <summary>The sequence in the database's own default schema, which neither side says.</summary>
    public sealed class DrawnInTheDefaultSchema : ITestModel
    {
        public static void Build(ModelBuilder modelBuilder)
        {
            modelBuilder.HasSequence<int>("Numbers");
            Tickets(modelBuilder, null);
        }
    }

    /// <summary>The same sequence of another type, and the default says the schema: <c>dbo</c>.</summary>
    public sealed class DrawnInDboOfAnotherType : ITestModel
    {
        public static void Build(ModelBuilder modelBuilder)
        {
            modelBuilder.HasSequence<short>("Numbers");
            Tickets(modelBuilder, "dbo");
        }
    }

    public sealed class DrawnInDbo : ITestModel
    {
        public static void Build(ModelBuilder modelBuilder)
        {
            modelBuilder.HasSequence<int>("Numbers");
            Tickets(modelBuilder, "dbo");
        }
    }
}

/// <summary>A context with the package and <see cref="DrawnNumberContributor" /> beside it.</summary>
internal static class SequenceContexts
{
    public static Db<TModel> Of<TModel>(string? connection = null) where TModel : ITestModel
    {
        var builder = new DbContextOptionsBuilder<Db<TModel>>()
            .ConfigureWarnings(w => w.Ignore(CoreEventId.ManyServiceProvidersCreatedWarning))
            .UseSqlServer(connection ?? Contexts.Offline, o => o.UseSchemaKit());
        ((IDbContextOptionsBuilderInfrastructure)builder).AddOrUpdateExtension(new DrawnNumberExtension());
        return new(builder.Options);
    }

    private sealed class DrawnNumberExtension : IDbContextOptionsExtension
    {
        public DbContextOptionsExtensionInfo Info => field ??= new ExtensionInfo(this);

        public void ApplyServices(IServiceCollection services) => services.AddSchemaContributor<DrawnNumberContributor>();

        public void Validate(IDbContextOptions options)
        {
        }

        private sealed class ExtensionInfo(IDbContextOptionsExtension extension) : DbContextOptionsExtensionInfo(extension)
        {
            public override bool IsDatabaseProvider => false;

            public override string LogFragment => "";

            public override int GetServiceProviderHashCode() => 0;

            public override bool ShouldUseSameServiceProvider(DbContextOptionsExtensionInfo other) => other is ExtensionInfo;

            public override void PopulateDebugInfo(IDictionary<string, string> debugInfo) => debugInfo["Test:DrawnNumber"] = "1";
        }
    }
}
