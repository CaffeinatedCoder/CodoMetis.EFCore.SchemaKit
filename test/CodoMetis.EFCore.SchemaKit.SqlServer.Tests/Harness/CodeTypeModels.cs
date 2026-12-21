using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.Extensions.DependencyInjection;

namespace CodoMetis.EFCore.SchemaKit.SqlServer.Tests.Harness;

// What a table is made of, on SQL Server (#115): an alias type, created before the tables,
// written against the public contract alone. Nothing this repository ships is created there.

/// <summary>An alias type over <c>nvarchar(20)</c>, in a schema.</summary>
public sealed record CodeType : ISchemaDeclaration<CodeType>, IModelSchemaObject
{
    public static string OwnerId => "Test.CodeType";

    public string Owner => OwnerId;

    public string Kind => "type";

    public string? Schema { get; init; }

    public string? Name { get; init; }

    public ValueList<string>? Signature => null;

    public int Epoch { get; init; } = 1;

    public void Write(SchemaJsonWriter writer)
    {
    }

    public static CodeType Read(SchemaDeclarationHeader header, SchemaJsonReader reader)
        => new() { Schema = header.Schema, Name = header.Name, Epoch = header.Epoch };
}

public sealed record CodeTypeDescriptor(QualifiedName Name) : ISchemaDescriptor
{
    public SchemaScope Scope => new SchemaScope.Schema(Name.Schema);

    public ValueList<Dependency> Dependencies => [];

    public ISchemaDescriptor WithName(QualifiedName name) => this with { Name = name };
}

public sealed class CodeTypeContributor(SchemaContributorDependencies dependencies)
    : ModelSchemaContributor<CodeType, CodeTypeDescriptor>(dependencies)
{
    public override SchemaPlacement Placement => SchemaPlacement.BeforeTables;

    protected override CodeTypeDescriptor Resolve(CodeType declaration, SchemaResolver resolver)
        => new(new QualifiedName(declaration.Schema is { } schema ? resolver.Dialect.Identifier(schema) : resolver.DefaultSchema, resolver.Dialect.Identifier(declaration.Name!)));

    protected override void Create(CodeTypeDescriptor descriptor, SchemaSql sql) => sql.Statement($"CREATE TYPE {descriptor.Name} FROM nvarchar(20) NOT NULL");

    protected override void Drop(CodeTypeDescriptor descriptor, SchemaSql sql) => sql.Statement($"DROP TYPE {descriptor.Name}");

    protected override SchemaChange Plan(CodeTypeDescriptor from, CodeTypeDescriptor to, SchemaSql sql) => new SchemaChange.Rebuild();

    protected override Impact ImpactOf(CodeTypeDescriptor descriptor, BaseChange change) => new Impact.Unaffected();

    protected override IEnumerable<SchemaDiagnostic> Check(SchemaCheck<CodeType, CodeTypeDescriptor> model) => [];

    protected override IEnumerable<NameClaim> Claims(CodeTypeDescriptor descriptor) => [];
}

public sealed class Coded
{
    public int Id { get; set; }
    public string Code { get; set; } = "";
}

public static class CodeTypeModels
{
    /// <summary>A table in <c>dbo</c> whose column is plain text.</summary>
    public sealed class PlainColumn : ITestModel
    {
        public static void Build(ModelBuilder modelBuilder)
            => modelBuilder.Entity<Coded>().ToTable("Items").Property(x => x.Code).HasMaxLength(20);
    }

    /// <summary>The type in a schema nothing of EF Core's is in, beside that table.</summary>
    public sealed class TypeAlone : ITestModel
    {
        public static void Build(ModelBuilder modelBuilder)
        {
            PlainColumn.Build(modelBuilder);
            modelBuilder.Model.Declare([new CodeType { Schema = "codes", Name = "code" }]);
        }
    }

    /// <summary>The type in the schema of a table that is made of it: EF Core creates the schema and the table.</summary>
    public sealed class ColumnOfTheType : ITestModel
    {
        public static void Build(ModelBuilder modelBuilder)
        {
            modelBuilder.Entity<Coded>().ToTable("Items", "codes").Property(x => x.Code).HasColumnType("[codes].[code]");
            modelBuilder.Model.Declare([new CodeType { Schema = "codes", Name = "code" }]);
        }
    }
}

/// <summary>A context with the package and <see cref="CodeTypeContributor" /> beside it.</summary>
internal static class CodeTypeContexts
{
    public static Db<TModel> Of<TModel>(string? connection = null) where TModel : ITestModel
    {
        var builder = new DbContextOptionsBuilder<Db<TModel>>()
            .ConfigureWarnings(w => w.Ignore(CoreEventId.ManyServiceProvidersCreatedWarning))
            .UseSqlServer(connection ?? Contexts.Offline, o => o.UseSchemaKit());
        ((IDbContextOptionsBuilderInfrastructure)builder).AddOrUpdateExtension(new CodeTypeExtension());
        return new(builder.Options);
    }

    private sealed class CodeTypeExtension : IDbContextOptionsExtension
    {
        public DbContextOptionsExtensionInfo Info => field ??= new ExtensionInfo(this);

        public void ApplyServices(IServiceCollection services) => services.AddSchemaContributor<CodeTypeContributor>();

        public void Validate(IDbContextOptions options)
        {
        }

        private sealed class ExtensionInfo(IDbContextOptionsExtension extension) : DbContextOptionsExtensionInfo(extension)
        {
            public override bool IsDatabaseProvider => false;

            public override string LogFragment => "";

            public override int GetServiceProviderHashCode() => 0;

            public override bool ShouldUseSameServiceProvider(DbContextOptionsExtensionInfo other) => other is ExtensionInfo;

            public override void PopulateDebugInfo(IDictionary<string, string> debugInfo) => debugInfo["Test:CodeType"] = "1";
        }
    }
}
