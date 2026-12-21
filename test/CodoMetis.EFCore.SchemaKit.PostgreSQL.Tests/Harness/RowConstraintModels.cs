using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.Extensions.DependencyInjection;

namespace CodoMetis.EFCore.SchemaKit.PostgreSQL.Tests.Harness;

/// <summary>A ticket that may not be deleted once it is guarded.</summary>
public sealed class Pass
{
    public int Id { get; set; }
    public string Status { get; set; } = "";
}

/// <summary>A levy of a TPC hierarchy: a toll and a penalty, each in a table of its own in a schema of its own.</summary>
public abstract class Levy
{
    public int Id { get; set; }
    public int Cents { get; set; }
}

public sealed class Toll : Levy;

public sealed class Penalty : Levy;

/// <summary>
/// A model whose context registers <see cref="RowTriggerContributor" /> beside the package, for
/// an object of a table that needs the function.
/// </summary>
public interface IGuardedModel : ITestModel;

/// <summary>The models of the row guard's function (#446).</summary>
public static class RowConstraintModels
{
    public const string Function = PgRowConstraintFunction.FunctionName;

    /// <summary>The statement the package writes for the function in <c>public</c>, to the character.</summary>
    public const string CreateInPublic =
        "CREATE FUNCTION public.codometis_row_constraint() RETURNS trigger LANGUAGE plpgsql AS $$BEGIN RAISE EXCEPTION USING ERRCODE = 'check_violation', MESSAGE = COALESCE(TG_ARGV[0], pg_catalog.format('%s on table %I violates row constraint %I', TG_OP, TG_TABLE_NAME, TG_NAME)), CONSTRAINT = TG_NAME, TABLE = TG_TABLE_NAME, SCHEMA = TG_TABLE_SCHEMA; END$$;";

    public const string DropInPublic = "DROP FUNCTION public.codometis_row_constraint();";

    public static string CreateIn(string schema) => CreateInPublic.Replace("public.", schema + ".", StringComparison.Ordinal);

    public static string DropIn(string schema) => DropInPublic.Replace("public.", schema + ".", StringComparison.Ordinal);

    private static ModelBuilder Vouchers(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<Pass>().ToTable("tickets");
        return modelBuilder;
    }

    /// <summary>No table and nothing declared: where a first migration starts.</summary>
    public sealed class Nothing : ITestModel
    {
        public static void Build(ModelBuilder modelBuilder)
        {
        }
    }

    /// <summary>The table and no function.</summary>
    public sealed class Bare : ITestModel
    {
        public static void Build(ModelBuilder modelBuilder) => Vouchers(modelBuilder);
    }

    /// <summary>The function in the schema an object without one is in: <c>public</c>.</summary>
    public sealed class InTheDefaultSchema : ITestModel
    {
        public static void Build(ModelBuilder modelBuilder) => Vouchers(modelBuilder).DeclarePostgres(pg => [pg.RowConstraintFunction()]);
    }

    /// <summary>The same function with its schema named: another key, and one object.</summary>
    public sealed class InPublicNamed : ITestModel
    {
        public static void Build(ModelBuilder modelBuilder) => Vouchers(modelBuilder).DeclarePostgres(pg => [pg.RowConstraintFunction("public")]);
    }

    /// <summary>Another context's model on the same database: a table of its own, and the function in the same schema.</summary>
    public sealed class AnotherContextInTheDefaultSchema : ITestModel
    {
        public static void Build(ModelBuilder modelBuilder)
        {
            modelBuilder.Entity<Pass>().ToTable("other_tickets");
            modelBuilder.DeclarePostgres(pg => [pg.RowConstraintFunction()]);
        }
    }

    /// <summary>Both: one object declared twice.</summary>
    public sealed class UnsaidAndNamed : ITestModel
    {
        public static void Build(ModelBuilder modelBuilder) => Vouchers(modelBuilder).DeclarePostgres(pg => [pg.RowConstraintFunction(), pg.RowConstraintFunction("public")]);
    }

    /// <summary>The function in a schema no table of EF Core's is in: nothing ensures the schema.</summary>
    public sealed class InASchemaOfItsOwn : ITestModel
    {
        public static void Build(ModelBuilder modelBuilder) => Vouchers(modelBuilder).DeclarePostgres(pg => [pg.RowConstraintFunction("guards")]);
    }

    /// <summary>The model's default schema stated as <c>public</c>, which Npgsql writes a move back to.</summary>
    public sealed class DefaultPublic : ITestModel
    {
        public static void Build(ModelBuilder modelBuilder) => Vouchers(modelBuilder.HasDefaultSchema("public")).DeclarePostgres(pg => [pg.RowConstraintFunction()]);
    }

    /// <summary>The model's default schema is <c>ledger</c>: the table and the function without a schema move there.</summary>
    public sealed class DefaultLedger : ITestModel
    {
        public static void Build(ModelBuilder modelBuilder) => Vouchers(modelBuilder.HasDefaultSchema("ledger")).DeclarePostgres(pg => [pg.RowConstraintFunction()]);
    }

    /// <summary>
    /// A TPC hierarchy whose tables are in two schemas, and the function declared in each: two
    /// objects, whatever the hierarchy.
    /// </summary>
    public sealed class TwoSchemas : ITestModel
    {
        public static void Build(ModelBuilder modelBuilder)
        {
            Charges(modelBuilder);
            modelBuilder.DeclarePostgres(pg => [pg.RowConstraintFunction("billing"), pg.RowConstraintFunction("audit")]);
        }
    }

    /// <summary>The hierarchy alone, on a context that knows the guard.</summary>
    public sealed class GuardedChargesAlone : IGuardedModel
    {
        public static void Build(ModelBuilder modelBuilder) => Charges(modelBuilder);
    }

    /// <summary>The hierarchy alone.</summary>
    public sealed class ChargesAlone : ITestModel
    {
        public static void Build(ModelBuilder modelBuilder) => Charges(modelBuilder);
    }

    private static void Charges(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<Levy>().UseTpcMappingStrategy();
        modelBuilder.Entity<Toll>().ToTable("fees", "billing");
        modelBuilder.Entity<Penalty>().ToTable("fines", "audit");
    }

    /// <summary>The function and a guard on the table that calls it.</summary>
    public sealed class Guarded : IGuardedModel
    {
        public static void Build(ModelBuilder modelBuilder)
            => Vouchers(modelBuilder)
                .DeclarePostgres(pg => [pg.RowConstraintFunction()])
                .Entity<Pass>().Metadata.Declare([new RowTrigger { Name = "rc_tickets" }]);
    }

    /// <summary>The guard without the function it needs.</summary>
    public sealed class GuardedWithoutTheFunction : IGuardedModel
    {
        public static void Build(ModelBuilder modelBuilder)
            => Vouchers(modelBuilder).Entity<Pass>().Metadata.Declare([new RowTrigger { Name = "rc_tickets" }]);
    }

    /// <summary>The table alone, on a context that knows the guard.</summary>
    public sealed class GuardedBare : IGuardedModel
    {
        public static void Build(ModelBuilder modelBuilder) => Vouchers(modelBuilder);
    }

    /// <summary>The TPC hierarchy, the function in both schemas, and a guard on the root: one in each table, each calling the function of its table's schema.</summary>
    public sealed class GuardedTwoSchemas : IGuardedModel
    {
        public static void Build(ModelBuilder modelBuilder)
        {
            Charges(modelBuilder);
            modelBuilder.DeclarePostgres(pg => [pg.RowConstraintFunction("billing"), pg.RowConstraintFunction("audit")]);
            modelBuilder.Entity<Levy>().Metadata.Declare([new RowTrigger()]);
        }
    }
}

// An object of a table that needs the function, as #47's trigger will: written here against the
// public contract alone, since the guard's trigger and its factory are #47's. It calls the
// function of its own table's schema, or of the schema it names.

/// <summary>A trigger that refuses every delete of its table's rows through the row guard's function.</summary>
public sealed record RowTrigger : ISchemaDeclaration<RowTrigger>
{
    public static string OwnerId => "Test.PgRowTrigger";

    public string Owner => OwnerId;

    public string Kind => "delete";

    public string? Name { get; init; }

    public int Epoch { get; init; } = 1;

    /// <summary>The schema of the function it calls, or null for its table's.</summary>
    public string? FunctionSchema { get; init; }

    public void Write(SchemaJsonWriter writer) => writer.OptionalString("functionSchema", FunctionSchema);

    public static RowTrigger Read(SchemaDeclarationHeader header, SchemaJsonReader reader)
        => new() { Name = header.Name, Epoch = header.Epoch, FunctionSchema = reader.OptionalString("functionSchema") };
}

/// <param name="Function">The function it calls, with its schema.</param>
public sealed record RowTriggerDescriptor(TableRef Table, QualifiedName Name, QualifiedName Function) : ISchemaDescriptor
{
    public SchemaScope Scope => new SchemaScope.Table(Table);

    public ValueList<Dependency> Dependencies
        => [new Dependency.SchemaObject(PgRowConstraintFunction.OwnerId, new SchemaScope.Schema(Function.Schema), Function)];

    public ISchemaDescriptor WithName(QualifiedName name) => this with { Name = name };
}

public sealed class RowTriggerContributor(SchemaContributorDependencies dependencies)
    : SchemaContributor<RowTrigger, RowTriggerDescriptor>(dependencies), ICatalogProbe
{
    /// <summary>The trigger on its table, and the function it calls: enough for the live tests' verifier to judge the databases they leave.</summary>
    public async Task<IReadOnlyList<CatalogFinding>> ProbeAsync(IReadOnlyList<ISchemaDescriptor> objects, CatalogProbeContext context, CancellationToken cancellationToken)
    {
        List<CatalogFinding> findings = [];
        foreach (var trigger in objects.Cast<RowTriggerDescriptor>())
        {
            await using var command = context.Connection.CreateCommand();
            command.Transaction = context.Transaction;
            command.CommandText =
                $"""
                SELECT fn.nspname || '.' || f.proname
                FROM pg_catalog.pg_trigger g
                JOIN pg_catalog.pg_class t ON t.oid = g.tgrelid
                JOIN pg_catalog.pg_namespace tn ON tn.oid = t.relnamespace
                JOIN pg_catalog.pg_proc f ON f.oid = g.tgfoid
                JOIN pg_catalog.pg_namespace fn ON fn.oid = f.pronamespace
                WHERE tn.nspname = '{trigger.Table.Schema?.Name ?? "public"}' AND t.relname = '{trigger.Table.Name.Name}' AND g.tgname = '{trigger.Name.Name.Name}'
                """;
            var calls = (string?)await command.ExecuteScalarAsync(cancellationToken);
            var declared = $"{trigger.Function.Schema!.Name}.{trigger.Function.Name.Name}";
            findings.Add(calls is null ? new CatalogFinding.Missing()
                : calls == declared ? new CatalogFinding.Present()
                : new CatalogFinding.Different([new CatalogDifference("calls", declared, calls)]));
        }

        return findings;
    }

    // Ahead of the function by its placement: what puts the function first is the dependency alone.
    public override SchemaPlacement Placement => SchemaPlacement.AfterTables(order: -10);

    protected override RowTriggerDescriptor Resolve(RowTrigger declaration, TableResolver resolver)
    {
        var schema = declaration.FunctionSchema is { } written ? resolver.Dialect.Identifier(written) : resolver.Table.Schema ?? resolver.DefaultSchema;
        return new(
            resolver.Table,
            new QualifiedName(null, resolver.Name(declaration.Name, "rc", [])),
            new QualifiedName(schema, resolver.Dialect.Identifier(PgRowConstraintFunction.FunctionName)));
    }

    protected override void Create(RowTriggerDescriptor descriptor, SchemaSql sql)
        => sql.Statement($"CREATE TRIGGER {descriptor.Name.Name} BEFORE DELETE ON {descriptor.Table} FOR EACH ROW EXECUTE FUNCTION {descriptor.Function}()");

    protected override void Drop(RowTriggerDescriptor descriptor, SchemaSql sql)
        => sql.Statement($"DROP TRIGGER {descriptor.Name.Name} ON {descriptor.Table}");

    protected override SchemaChange Plan(RowTriggerDescriptor from, RowTriggerDescriptor to, SchemaSql sql) => new SchemaChange.Rebuild();

    protected override Impact ImpactOf(RowTriggerDescriptor descriptor, BaseChange change) => change switch
    {
        BaseChange.TableRenamed or BaseChange.TableMoved  => new Impact.Follows(),
        BaseChange.TableDropped or BaseChange.TableRebuilt => new Impact.Lost(),
        _                                                  => new Impact.Unaffected(),
    };

    protected override IEnumerable<NameClaim> Claims(RowTriggerDescriptor descriptor) => [];
}

/// <summary>Registers <see cref="RowTriggerContributor" />, as a package for the trigger would.</summary>
internal sealed class RowTriggerExtension : IDbContextOptionsExtension
{
    public DbContextOptionsExtensionInfo Info => field ??= new ExtensionInfo(this);

    public void ApplyServices(IServiceCollection services) => services.AddSchemaContributor<RowTriggerContributor>();

    public void Validate(IDbContextOptions options)
    {
    }

    private sealed class ExtensionInfo(IDbContextOptionsExtension extension) : DbContextOptionsExtensionInfo(extension)
    {
        public override bool IsDatabaseProvider => false;

        public override string LogFragment => "";

        public override int GetServiceProviderHashCode() => 0;

        public override bool ShouldUseSameServiceProvider(DbContextOptionsExtensionInfo other) => other is ExtensionInfo;

        public override void PopulateDebugInfo(IDictionary<string, string> debugInfo) => debugInfo["Test:PgRowTrigger"] = "1";
    }
}
