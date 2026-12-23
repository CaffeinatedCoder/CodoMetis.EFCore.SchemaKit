using System.Reflection;
using CodoMetis.EFCore.SchemaKit.Infrastructure.Internal;

namespace CodoMetis.EFCore.SchemaKit.Contributors.Internal;

/// <summary>
/// The checks of a contributor's answers, shared by its two base classes,
/// <see cref="SchemaContributor{TDeclaration, TDescriptor}" /> and
/// <see cref="ModelSchemaContributor{TDeclaration, TDescriptor}" />: what the kernel holds an answer
/// to before it acts on it is the same for an object of a table and for one of the model.
/// </summary>
internal static class ContributorAnswers
{
    /// <summary>
    /// Refuses a descriptor type that is not a record. C# cannot constrain a type argument to one,
    /// and a descriptor that compares by reference never equals its counterpart on the other side
    /// of a diff: every migration would drop and create the object.
    /// </summary>
    public static void RequireRecord(Type contributor, Type descriptor)
    {
        if (descriptor.GetProperty("EqualityContract", BindingFlags.Instance | BindingFlags.NonPublic) is null)
            throw new InvalidOperationException(SchemaKitStrings.DescriptorIsNotARecord(contributor, descriptor));
    }

    /// <summary>What <c>Resolve</c> answered, held to what every descriptor is held to.</summary>
    public static ISchemaDescriptor Resolved(ISchemaContributor contributor, ISchemaDescriptor? descriptor, bool mayNeedItself)
    {
        if (descriptor is null)
            throw new InvalidOperationException(SchemaKitStrings.ResolveReturnedNull(contributor.GetType()));

        // The kernel's order and its check that a dependency is declared both pass over an object
        // that names itself, which a recursive function may. A descriptor that does so without
        // saying it may reached the database and was refused there, at apply on a new one (#319).
        if (!mayNeedItself && descriptor.Dependencies.OfType<Dependency.SchemaObject>().Any(needed =>
                needed.Owner == contributor.Owner && needed.Scope == descriptor.Scope && needed.Name == descriptor.Name))
            throw new InvalidOperationException(SchemaKitStrings.DescriptorNeedsItself(contributor.GetType(), descriptor.Name));

        // The kernel names an object by its name, and matches a dependency by scope and name
        // together: a schema held in the scope alone would make two objects of two schemas one
        // line of the verifier's report, and a dependency written with the schema would find
        // nothing (#312).
        if (!Agree(descriptor.Scope, descriptor.Name))
            throw new InvalidOperationException(SchemaKitStrings.ScopeAndNameDisagree(contributor.GetType(), descriptor.Name, descriptor.Scope));

        return descriptor;
    }

    /// <summary>Whether a name says what its scope says of the schema: <see cref="ISchemaDescriptor.Name" />.</summary>
    private static bool Agree(SchemaScope scope, QualifiedName name) => scope switch
    {
        SchemaScope.Schema schema => name.Schema == schema.Name,
        SchemaScope.Table table   => name.Schema is null || name.Schema == table.Ref.Schema,
        SchemaScope.Database      => name.Schema is null,
        null                      => false,
    };

    /// <summary>
    /// What <c>Plan</c> answered, held to the statements it wrote. The answer and the statements
    /// have to agree, or a change is lost in one of two ways: an InPlace with nothing written
    /// changes nothing, and statements beside a Rebuild or a None would be thrown away by a kernel
    /// that believed the answer.
    /// </summary>
    public static SchemaChange Planned(ISchemaContributor contributor, ISchemaDescriptor to, SchemaSql sql, Func<SchemaChange?> plan)
    {
        ArgumentNullException.ThrowIfNull(sql);

        var before = sql.Operations.Count;
        var change = plan() ?? throw new InvalidOperationException(SchemaKitStrings.PlanReturnedNull(contributor.GetType()));
        var written = sql.Operations.Count - before;

        if (change is SchemaChange.InPlace && written == 0)
            throw new InvalidOperationException(SchemaKitStrings.InPlaceWithoutStatements(contributor.GetType(), to.Name));
        if (change is not SchemaChange.InPlace && written > 0)
            throw new InvalidOperationException(SchemaKitStrings.StatementsWithoutInPlace(contributor.GetType(), to.Name, change.GetType().Name));

        return change;
    }

    /// <summary>
    /// What <c>Check</c> answered, held to what a finding is: a list, of findings that are not
    /// null, none with an id of a range of the kernel's own. A finding under <c>SK1001</c> would be
    /// read as a name taken twice by a consumer that routes by the id, whatever it said.
    /// </summary>
    public static IReadOnlyList<SchemaDiagnostic> Checked<TDeclaration, TDescriptor>(
        ISchemaContributor contributor,
        SchemaCheck<ISchemaObject, ISchemaDescriptor> model,
        Func<SchemaCheck<TDeclaration, TDescriptor>, IEnumerable<SchemaDiagnostic>?> check)
        where TDeclaration : class, ISchemaObject
        where TDescriptor : class, ISchemaDescriptor
    {
        ArgumentNullException.ThrowIfNull(model);

        var typed = new SchemaCheck<TDeclaration, TDescriptor>(
            [.. model.Objects.Select(item => new CheckedObject<TDeclaration, TDescriptor>(
                Own<TDeclaration>(contributor.Owner, item.Declaration), Own<TDescriptor>(contributor.Owner, item.Descriptor), item.Table, item.Description))],
            model.Model);

        var answer = check(typed) ?? throw new InvalidOperationException(SchemaKitStrings.CheckReturnedNull(contributor.GetType()));

        List<SchemaDiagnostic> findings = [];
        foreach (var finding in answer)
        {
            if (finding is null)
                throw new InvalidOperationException(SchemaKitStrings.CheckReturnedANullFinding(contributor.GetType()));
            findings.Add(OfItsOwn(contributor, finding));
        }

        return findings;
    }

    /// <summary>A finding under an id a package may use, whichever way the package said it.</summary>
    public static SchemaDiagnostic OfItsOwn(ISchemaContributor contributor, SchemaDiagnostic finding)
        => IsTheKernels(finding.Id)
            ? throw new InvalidOperationException(SchemaKitStrings.CheckAnsweredAKernelId(contributor.GetType(), finding.Id))
            : finding;

    // SK1xxx the kernel's findings, SK2xxx the analyzer's, SK9xxx the contract's mark (#44). In
    // any case: a reader that routes by id without minding the case would take sk1001 for a name
    // collision. Which package has which other block is no code of the kernel's, which names no
    // provider: SchemaDiagnostic's documentation says it, and each package's tests hold it. An
    // empty or blank id never arrives here, since SchemaDiagnostic's constructor refuses it.
    private static bool IsTheKernels(string id)
        => id.Length > 3
           && id.StartsWith("SK", StringComparison.OrdinalIgnoreCase)
           && id[2] is '1' or '2' or '9'
           && !id.AsSpan(2).ContainsAnyExceptInRange('0', '9');

    /// <summary>A value the kernel routed to a contributor, as the contributor's own type.</summary>
    public static T Own<T>(string owner, object? value) where T : class
    {
        ArgumentNullException.ThrowIfNull(value);
        return value as T ?? throw new InvalidOperationException(SchemaKitStrings.RoutedToTheWrongContributor(value.GetType(), owner, typeof(T)));
    }
}
