using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace CodoMetis.EFCore.SchemaKit.SecondProvider.Tests.SqlServer;

// A trigger on SQL Server as a package outside the repository has to write one: against the
// kernel's public contract, with no InternalsVisibleTo (issue 156). CREATE TRIGGER has to begin
// its batch, and EF Core writes a migration into a script as one batch, so the statement stands
// inside EXEC, as one string constant with the trigger's line breaks in it. It is not the row
// guard (issue 47) and ships nowhere: it is the evidence that the contract can write it.

/// <summary>
/// A trigger that refuses a row inserted or updated with a value in a column, with a message of
/// its own. Its body is several lines.
/// </summary>
/// <param name="Column">The column, as a property path.</param>
/// <param name="Refused">The value a row may not hold there.</param>
/// <param name="Message">What the trigger refuses the row with.</param>
public sealed record ProbeTrigger(string Column, string Refused, string Message) : ISchemaDeclaration<ProbeTrigger>
{
    public static string OwnerId => "Probe.SqlServerTrigger";

    public string Owner => OwnerId;

    public string Kind => "refusing";

    /// <summary>The trigger's name, or null for <c>TR_{table}_{column}</c>.</summary>
    public string? Name { get; init; }

    public int Epoch { get; init; } = 1;

    public void Write(SchemaJsonWriter writer)
    {
        writer.String("column", Column);
        writer.String("refused", Refused);
        writer.String("message", Message);
    }

    public static ProbeTrigger Read(SchemaDeclarationHeader header, SchemaJsonReader reader)
        => new(reader.String("column"), reader.String("refused"), reader.String("message")) { Name = header.Name, Epoch = header.Epoch };
}

/// <summary>The entry point a consumer would have.</summary>
public static class ProbeTriggerDeclarationExtensions
{
    public static EntityTypeBuilder<TEntity> DeclareProbeTrigger<TEntity>(this EntityTypeBuilder<TEntity> builder, ProbeTrigger trigger)
        where TEntity : class
    {
        builder.Metadata.Declare([trigger]);
        return builder;
    }
}

/// <summary>A trigger as SQL Server holds it.</summary>
/// <param name="Table">The table.</param>
/// <param name="Name">The trigger's name, with its table's schema: a trigger is an object of the schema.</param>
/// <param name="Column">The column the trigger reads.</param>
/// <param name="Refused">The value, as a literal.</param>
/// <param name="Message">The message, as a literal.</param>
internal sealed record ProbeTriggerDescriptor(
    TableRef Table,
    QualifiedName Name,
    SqlFragment Column,
    SqlFragment Refused,
    SqlFragment Message) : ISchemaDescriptor
{
    public SchemaScope Scope => new SchemaScope.Table(Table);

    public ValueList<Dependency> Dependencies => Column.Dependencies;

    public ISchemaDescriptor WithName(QualifiedName name) => this with { Name = name };
}

/// <summary>How <see cref="ProbeTriggerContributor" /> writes its create, for the tests that show why it is written as it is.</summary>
internal enum TriggerWritten
{
    /// <summary><c>EXEC</c> of the statement as one constant, which the dialect writes: the contributor's own form.</summary>
    AsOneConstant,

    /// <summary><c>EXEC</c> of the provider's literal of the statement's text: the way round the contract before issue 156.</summary>
    ThroughTheLiteral,

    /// <summary>The statement as it is.</summary>
    AsAPlainStatement,
}

/// <summary>Renders <see cref="ProbeTrigger" />: <c>EXEC(N'CREATE TRIGGER …')</c>, <c>DROP TRIGGER</c>.</summary>
internal sealed class ProbeTriggerContributor(SchemaContributorDependencies dependencies)
    : SchemaContributor<ProbeTrigger, ProbeTriggerDescriptor>(dependencies)
{
    public override SchemaPlacement Placement => SchemaPlacement.AfterTables(order: 20);

    /// <summary>For the tests that show what the form is for.</summary>
    public TriggerWritten Written { get; set; } = TriggerWritten.AsOneConstant;

    /// <summary>Every descriptor this contributor resolved, in order.</summary>
    public List<ProbeTriggerDescriptor> Resolved { get; } = [];

    protected override ProbeTriggerDescriptor Resolve(ProbeTrigger declaration, TableResolver resolver)
    {
        var column = resolver.Column(declaration.Column).As(ColumnRole.Condition);
        var descriptor = new ProbeTriggerDescriptor(
            resolver.Table,
            new QualifiedName(resolver.Table.Schema, resolver.Name(declaration.Name, "TR", [column])),
            column,
            resolver.Sql.Literal(declaration.Refused),
            resolver.Sql.Literal(declaration.Message));

        Resolved.Add(descriptor);
        return descriptor;
    }

    protected override void Create(ProbeTriggerDescriptor descriptor, SchemaSql sql)
    {
        var create = sql.Fragment($"""
            CREATE TRIGGER {descriptor.Name} ON {descriptor.Table} AFTER INSERT, UPDATE AS
            BEGIN
                SET NOCOUNT ON;
                IF EXISTS (SELECT 1 FROM inserted WHERE {descriptor.Column} = {descriptor.Refused})
                    THROW 50000, {descriptor.Message}, 1;
            END
            """);

        switch (Written)
        {
            // CREATE TRIGGER has to begin its batch (Msg 111 in the migrations script) and cannot
            // stand inside the idempotent script's IF … BEGIN … END (Msg 156). Inside EXEC it is
            // a statement the server compiles when it runs, and stands anywhere.
            case TriggerWritten.AsOneConstant:
                sql.Statement($"EXEC({sql.StatementConstant(create)})");
                break;

            // The provider's literal of a text with line breaks is a CONCAT, which EXEC does not
            // take (Msg 102), on every path.
            case TriggerWritten.ThroughTheLiteral:
                sql.Statement($"EXEC({sql.Literal(create.ToString())})");
                break;

            case TriggerWritten.AsAPlainStatement:
                sql.Statement($"{create}");
                break;
        }
    }

    // DROP TRIGGER may stand anywhere in a batch. No IF EXISTS.
    protected override void Drop(ProbeTriggerDescriptor descriptor, SchemaSql sql)
        => sql.Statement($"DROP TRIGGER {descriptor.Name}");

    protected override SchemaChange Plan(ProbeTriggerDescriptor from, ProbeTriggerDescriptor to, SchemaSql sql) => new SchemaChange.Rebuild();

    // Nothing of a change under a trigger is measured here: the tests create one and no more. A
    // trigger's body names its columns as text, and the server keeps that text when a column is
    // renamed or dropped, so every change it reads is a rebuild around it, the cautious answer.
    protected override Impact ImpactOf(ProbeTriggerDescriptor descriptor, BaseChange change) => change switch
    {
        BaseChange.TableDropped => new Impact.Lost(),
        BaseChange.TableRebuilt => new Impact.Lost(),
        _                       => new Impact.RebuildAround(),
    };

    // Nothing of the model as a whole: SQL Server keeps any number of triggers on a table, and a
    // name taken twice is the kernel's to find.
    protected override IEnumerable<SchemaDiagnostic> Check(SchemaCheck<ProbeTrigger, ProbeTriggerDescriptor> model) => [];

    // A trigger is an object of its schema, as a table and a constraint are (sys.objects).
    protected override IEnumerable<NameClaim> Claims(ProbeTriggerDescriptor descriptor)
        => [new NameClaim(ProbeSqlServerDialect.SchemaObjects, new SchemaScope.Schema(descriptor.Table.Schema), descriptor.Name.Name)];
}
