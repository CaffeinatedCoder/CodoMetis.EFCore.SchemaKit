using System.Diagnostics;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace CodoMetis.EFCore.SchemaKit.PostgreSQL.Internal;

/// <summary>A row guard as the database holds it: a trigger of its table.</summary>
/// <param name="Table">The table.</param>
/// <param name="Name">The trigger's name. Without a schema: a trigger is named within its table.</param>
/// <param name="When">The condition over the row, each column written as <c>OLD</c>'s, or the empty fragment.</param>
/// <param name="Function">The function it calls, with its schema.</param>
/// <param name="FunctionDeclaredWith">The code that declares the function. Not compared: it says how a consumer writes it.</param>
/// <param name="Reads">
/// What the condition reads. Not compared: it follows from the condition, and two conditions that
/// are one SQL are one guard, whichever of them was written by hand.
/// </param>
internal sealed record PgRowConstraintDescriptor(
    TableRef Table,
    QualifiedName Name,
    SqlFragment When,
    QualifiedName Function,
    Operational<string> FunctionDeclaredWith,
    Operational<ValueList<Dependency>> Reads) : ISchemaDescriptor
{
    public SchemaScope Scope => new SchemaScope.Table(Table);

    public ValueList<Dependency> Dependencies =>
    [
        .. Reads.Value,
        new Dependency.SchemaObject(PgRowConstraintFunction.OwnerId, new SchemaScope.Schema(Function.Schema), Function)
        {
            DeclaredWith = new Operational<string?>(FunctionDeclaredWith.Value),
        },
    ];

    public ISchemaDescriptor WithName(QualifiedName name) => this with { Name = name };
}

/// <summary>
/// Renders <see cref="PgRowConstraint" />: a plain <c>CREATE TRIGGER</c> that calls the row guard's
/// function, a drop that names the trigger on its table, a rename in place. And reads the catalog
/// for one, for the verifier.
/// </summary>
internal sealed class PgRowConstraintContributor(SchemaContributorDependencies dependencies)
    : SchemaContributor<PgRowConstraint, PgRowConstraintDescriptor>(dependencies), ICatalogProbe
{
    // Behind every other object of a table. That the function is there first is not the
    // placement's to say but the dependency's.
    public override SchemaPlacement Placement => SchemaPlacement.AfterTables(order: 30);

    protected override PgRowConstraintDescriptor Resolve(PgRowConstraint declaration, TableResolver resolver)
    {
        var guard = declaration switch
        {
            PgRowConstraint.DeleteGuard delete => delete,
            _                                  => throw new UnreachableException($"A guard of the kind '{declaration.Kind}'."),
        };

        // Where pg.RowConstraintFunction() puts the function, by the same rule, and not the
        // schema of the guarded table: one declaration on the model serves every guard, the
        // copies of a TPC hierarchy in other schemas among them (decided with #47).
        var schema = guard.FunctionSchema is { } written
            ? resolver.Dialect.Identifier(written)
            : resolver.DefaultSchema ?? throw new InvalidOperationException(PgStrings.NoSchemaForTheFunction(PgRowConstraintFunction.FunctionName));

        // The name is always stated, so the prefix is never used. It goes through the resolver
        // all the same, which holds it to the 63 bytes the server keeps: a longer one is cut
        // with a notice, and the error the application reads has another name.
        var name = resolver.Name(guard.Name, "RC", []);

        return new PgRowConstraintDescriptor(
            resolver.Table,
            new QualifiedName(null, name),
            guard.When is { } when ? OfTheOldRow(when.Template, resolver, name) : SqlFragment.Empty,
            new QualifiedName(schema, resolver.Dialect.Identifier(PgRowConstraintFunction.FunctionName)),
            new Operational<string>(PgStrings.DeclaresTheRowConstraintFunction(schema == resolver.DefaultSchema ? null : schema.Name)),
            new Operational<ValueList<Dependency>>(guard.When is { } reads ? resolver.Template(reads.Template).As(ColumnRole.Condition).Dependencies : []));
    }

    /// <summary>
    /// The condition with every column it reads as a column of <c>OLD</c>, the row as it is before
    /// the delete. A trigger's condition has no other way to a column: the server refuses a bare
    /// one (42702) and one qualified by the table (42P01).
    /// </summary>
    /// <remarks>
    /// Audit: the resolver writes a template's columns bare, and has no way to write them as a
    /// row's. So the segments are walked here and each column is asked for by itself, which says
    /// the same as the resolver for everything but the qualifier. A <c>Template</c> of
    /// <see cref="TableResolver" /> that takes one would replace this, and can be added without
    /// breaking a contributor, since the kernel alone implements that class.
    /// </remarks>
    private static SqlFragment OfTheOldRow(SqlTemplate template, TableResolver resolver, Identifier guard)
    {
        var segments = template.Segments;
        var written = segments.Select((segment, at) => segment switch
        {
            // A column SQL written by hand names by its path stays a part of that SQL, which is
            // where the kernel looks for the SQL's end: for a comment it ends with, and for a
            // terminator.
            SqlSegment.Column column => OfTheOldRow(column.Path, resolver, guard).ToString() is var sql && IsWithinSqlByHand(segments, at)
                ? new SqlSegment.Raw(sql)
                : new SqlSegment.Text(sql),

            // Text of the package's names no column. SQL written by hand may name one
            // without a path, which nothing here sees; the server refuses it when the
            // migration is applied, since it names no row.
            SqlSegment.Text or SqlSegment.Raw => segment,
        });

        // Written anew from text, the condition has lost what was said against a column or a member
        // it reads, a name that is too long: the resolver says it of the template (#545).
        return resolver.Template(template).Findings.Aggregate(
            resolver.Template(SqlTemplate.Of(written)), (condition, finding) => condition.WithFinding(finding));
    }

    // Nothing but columns between this one and SQL written by hand, on either side.
    private static bool IsWithinSqlByHand(IReadOnlyList<SqlSegment> segments, int at)
        => segments.Take(at).Reverse().SkipWhile(segment => segment is SqlSegment.Column).FirstOrDefault() is SqlSegment.Raw
           || segments.Skip(at + 1).SkipWhile(segment => segment is SqlSegment.Column).FirstOrDefault() is SqlSegment.Raw;

    private static SqlFragment OfTheOldRow(string path, TableResolver resolver, Identifier guard)
    {
        var written = resolver.Column(path);
        if (written.IsColumn) return resolver.Sql.Fragment($"OLD.{written}");

        // A member of a JSON document: the dialect's expression over the document's column, which
        // is the first thing it reads, by itself or inside the cast or the decode around the
        // extraction (NpgsqlSchemaDialect.JsonMember). A form that is none of these is refused:
        // written without the row, the server would refuse the trigger, and guessed at, the
        // guard could read something else.
        var text = written.ToString();
        var container = written.Dependencies.OfType<Dependency.Column>().Single().Name;
        var column = $"{resolver.Dialect.Delimit(container)} ";
        foreach (var opening in (string[])["", "CAST(", "decode("])
        {
            if (text.StartsWith(opening + column, StringComparison.Ordinal))
                return resolver.Template(SqlTemplate.Of([new SqlSegment.Text($"({opening}OLD.{text[opening.Length..]})")]));
        }

        throw new InvalidOperationException(PgStrings.GuardCannotReadTheMember(guard.Name, path, text));
    }

    // A plain CREATE TRIGGER, never OR REPLACE: a trigger of the name on the table fails the
    // statement (42710) and is not replaced. No argument: the function makes the message, and
    // reads the name from the trigger itself, so a rename renames what the error says.
    protected override void Create(PgRowConstraintDescriptor descriptor, SchemaSql sql)
    {
        var when = descriptor.When.IsEmpty ? SqlFragment.Empty : sql.Fragment($" WHEN ({descriptor.When})");
        sql.Statement($"CREATE TRIGGER {descriptor.Name.Name} BEFORE DELETE ON {descriptor.Table} FOR EACH ROW{when} EXECUTE FUNCTION {descriptor.Function}()");
    }

    protected override void Drop(PgRowConstraintDescriptor descriptor, SchemaSql sql)
        => sql.Statement($"DROP TRIGGER {descriptor.Name.Name} ON {descriptor.Table}");

    // PostgreSQL renames a trigger and changes nothing else about one.
    protected override SchemaChange Plan(PgRowConstraintDescriptor from, PgRowConstraintDescriptor to, SchemaSql sql)
    {
        if (!from.WithName(to.Name).Equals(to)) return new SchemaChange.Rebuild();

        sql.Statement($"ALTER TRIGGER {from.Name.Name} ON {to.Table} RENAME TO {to.Name.Name}");
        return new SchemaChange.InPlace();
    }

    protected override Impact ImpactOf(PgRowConstraintDescriptor descriptor, BaseChange change)
        => PgImpact.Of(PgObjectKind.RowConstraint, descriptor.Dependencies, change);

    // A line break inside a quote of the statement (#514), as for an index. A guard whose function
    // the model does not declare is the kernel's finding (SK1005), which the dependency hands the
    // line to write.
    protected override IEnumerable<SchemaDiagnostic> Check(SchemaCheck<PgRowConstraint, PgRowConstraintDescriptor> model)
        => model.Objects.SelectMany(item => PgLineBreaks.Findings(item.Table!, item.Description, PartsOf(item.Declaration, item.Descriptor)));

    private static IEnumerable<PgPart> PartsOf(PgRowConstraint declaration, PgRowConstraintDescriptor guard) =>
    [
        new("name", declaration.Name ?? "", IsName: true),
        PgPart.Of("table", guard.Table.Name),
        PgPart.Of("table's schema", guard.Table.Schema),
        PgPart.Of("function's schema", guard.Function.Schema),
        PgPart.Sql("condition", guard.When),
    ];

    // A trigger is named within its table. The name is claimed among the table's constraints as
    // well, where the server takes both: a guard and a CHECK constraint raise the same 23514 with
    // the name as the constraint's, so an application could not tell which of the two refused its
    // row (#47).
    protected override IEnumerable<NameClaim> Claims(PgRowConstraintDescriptor descriptor) =>
    [
        new NameClaim(PgNameKinds.Trigger, new SchemaScope.Table(descriptor.Table), descriptor.Name.Name),
        new NameClaim(PgNameKinds.Constraint, new SchemaScope.Table(descriptor.Table), descriptor.Name.Name),
    ];

    public Task<IReadOnlyList<CatalogFinding>> ProbeAsync(IReadOnlyList<ISchemaDescriptor> objects, CatalogProbeContext context, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(objects);
        ArgumentNullException.ThrowIfNull(context);

        List<PgRowConstraintDescriptor> guards = [.. objects.Cast<PgRowConstraintDescriptor>()];
        return PgSession.InAsync(
            (NpgsqlConnection)context.Connection,
            (NpgsqlTransaction?)context.Transaction,
            session => PgTriggerCatalog.ProbeAsync(
                session,
                guards,
                guard => context.Statements(sql => Create(guard with { Table = PgShadow.Of(guard.Table, sql.Dialect) }, sql)),
                context.MayWrite,
                cancellationToken),
            cancellationToken);
    }
}
