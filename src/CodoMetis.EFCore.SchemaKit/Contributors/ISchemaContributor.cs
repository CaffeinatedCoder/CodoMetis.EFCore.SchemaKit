using System.Diagnostics.CodeAnalysis;
using CodoMetis.EFCore.SchemaKit.Contributors.Internal;
using CodoMetis.EFCore.SchemaKit.Infrastructure.Internal;
using CodoMetis.EFCore.SchemaKit.Migrations.Internal;
using Microsoft.EntityFrameworkCore.Metadata;

namespace CodoMetis.EFCore.SchemaKit;

// The pipeline, one type per stage:
//
//   declaration (ISchemaObject: paths, typed options)        what the model says
//     → descriptor (ISchemaDescriptor: identifiers, SQL)      Resolve, through a TableResolver,
//                                                             or a SchemaResolver for the model's
//     → statements (SchemaSql)                                Create / Drop / Plan
//     → MigrationOperation (SqlOperation)                     the kernel, never a contributor
//
// Create receives only the descriptor, which holds resolved identifiers and fragments, so a
// contributor cannot render a path the resolver did not see; and SchemaSql accepts only values that
// went through the dialect, so it cannot render a name the dialect did not see.

/// <summary>
/// A resolved declaration: what the database will hold, and what the differ compares. Two equal
/// descriptors are the same object; two that are equal but for the name are a rename.
/// </summary>
/// <remarks>
/// Implement it as a record whose members all compare by value (<see cref="ValueList{T}" /> for a
/// list, <see cref="Operational{T}" /> for what must not be compared). With reference equality the
/// differ would drop and create the object on every diff.
/// </remarks>
[Experimental(SchemaKitDiagnosticIds.ContributorContract)]
public interface ISchemaDescriptor
{
    /// <summary>Where the object lives: in a table, in a schema, or in the database as a whole.</summary>
    SchemaScope Scope { get; }

    /// <summary>
    /// The object's name. The schema part is set for a kind the database names within a schema and
    /// null for one it names within its table. It agrees with <see cref="Scope" />: the scope's
    /// schema for <see cref="SchemaScope.Schema" />, null or the table's schema for
    /// <see cref="SchemaScope.Table" /> (a PostgreSQL index is named in its table's schema), null
    /// for <see cref="SchemaScope.Database" />. <see cref="SchemaContributor{TDeclaration,TDescriptor}" />
    /// refuses a descriptor whose two disagree.
    /// </summary>
    QualifiedName Name { get; }

    /// <summary>
    /// Everything the object depends on. EF Core's operations are checked against this list and
    /// <see cref="ISchemaContributor.ImpactOf" /> is asked about each match, so a dependency left
    /// out is an operation that can remove or break the object unnoticed.
    /// </summary>
    ValueList<Dependency> Dependencies { get; }

    /// <summary>The same object under another name, for telling a rename from a change.</summary>
    ISchemaDescriptor WithName(QualifiedName name);
}

/// <summary>
/// What adds one kind of schema object to migrations. The kernel holds a list of these and routes
/// each declaration by <see cref="ISchemaObject.Owner" />; it never looks into a contributor's types,
/// and a contributor never sees another's.
/// </summary>
/// <remarks>
/// Derive from <see cref="SchemaContributor{TDeclaration, TDescriptor}" /> for objects of a table,
/// or from <see cref="ModelSchemaContributor{TDeclaration, TDescriptor}" /> for objects of a schema
/// or of the database, declared on the model. Each is this interface typed over one declaration
/// union and one descriptor. A class that implements the interface
/// itself is refused when it is registered: the base class is where an answer is checked before
/// the kernel acts on it. Every member is mandatory on purpose: an
/// optional hook is one a contributor compiled against an older contract does not have, and the
/// kernel would take its absence for "nothing to do".
/// </remarks>
[Experimental(SchemaKitDiagnosticIds.ContributorContract)]
public interface ISchemaContributor
{
    /// <summary>
    /// The owner of the declarations this contributor renders: the middle part of their annotation
    /// keys, <c>CodoMetis:{Owner}:{hash}</c>. Permanent once a snapshot holds it.
    /// </summary>
    string Owner { get; }

    /// <summary>Where this contributor's operations go relative to EF Core's own.</summary>
    SchemaPlacement Placement { get; }

    /// <summary>
    /// Turns a declaration into what the database will hold, for one side of a diff. A declaration
    /// of an entity type is handed a <see cref="TableResolver" />, one of the model a
    /// <see cref="SchemaResolver" /> without a table.
    /// </summary>
    ISchemaDescriptor Resolve(ISchemaObject declaration, SchemaResolver resolver);

    /// <summary>Writes the statements that create the object.</summary>
    /// <remarks>
    /// Asked for every object of the context's own model, in every diff and by the verifier, whether
    /// or not a migration creates it: what is said against a part of the statement
    /// (<see cref="SqlFragment.WithFinding" />) is found by writing it. So it writes the statement and
    /// does nothing else, and an exception here refuses every diff, the one that takes the object
    /// out of a snapshot among them. What a declaration says is no reason for one.
    /// </remarks>
    void Create(ISchemaDescriptor descriptor, SchemaSql sql);

    /// <summary>Writes the statements that drop the object. A drop names the object and never says <c>IF EXISTS</c>.</summary>
    void Drop(ISchemaDescriptor descriptor, SchemaSql sql);

    /// <summary>
    /// Decides what it takes to get from <paramref name="from" /> to <paramref name="to" />, two
    /// descriptors of the same object that are not equal. For <see cref="SchemaChange.InPlace" /> it
    /// writes the statements into <paramref name="sql" />; for the other answers it writes none.
    /// </summary>
    SchemaChange Plan(ISchemaDescriptor from, ISchemaDescriptor to, SchemaSql sql);

    /// <summary>
    /// What <paramref name="change" />, an operation of EF Core's on something the object depends
    /// on, does to the object in the database.
    /// </summary>
    Impact ImpactOf(ISchemaDescriptor descriptor, BaseChange change);

    /// <summary>
    /// Where the object stands among this contributor's own that one migration creates or drops:
    /// lower is created earlier and dropped later.
    /// </summary>
    int OrderOf(ISchemaDescriptor descriptor);

    /// <summary>The namespaces the object's name occupies.</summary>
    IEnumerable<NameClaim> Claims(ISchemaDescriptor descriptor);

    /// <summary>
    /// What the database would refuse, or hold otherwise than the model says, of this
    /// contributor's objects in the context's own model as a whole: a rule of a table or of the
    /// model that no one declaration can be held to, such as a second clustered index on a table.
    /// Asked once, with every object of the owner, where the kernel holds that model to its own
    /// rules, and never of a snapshot.
    /// </summary>
    /// <returns>
    /// Every finding at once, each a kind of <see cref="SchemaDiagnostic" /> with an id of the
    /// package's own range: the kernel raises them beside its own in one
    /// <see cref="SchemaValidationException" />. Empty where there is nothing to say.
    /// </returns>
    IReadOnlyList<SchemaDiagnostic> Check(SchemaCheck<ISchemaObject, ISchemaDescriptor> model);
}

/// <summary>
/// What <see cref="SchemaContributor{TDeclaration, TDescriptor}" /> is built from. A record, so a
/// service added to it later breaks no contributor's constructor.
/// </summary>
[Experimental(SchemaKitDiagnosticIds.ContributorContract)]
public sealed record SchemaContributorDependencies;

/// <summary>
/// The base a contributor of a table's objects derives from: typed over its own closed declaration
/// union and its own descriptor, so its switches are exhaustive and a new case is a compile error
/// in each of them. Its declarations are declared on an entity type, and resolved in each table the
/// type lands on.
/// </summary>
/// <remarks>
/// An object of a schema or of the database, which is on no table, is a
/// <see cref="ModelSchemaContributor{TDeclaration, TDescriptor}" />'s. Which of the two a
/// contributor is decides where its owner can be declared: <c>Declare</c> refuses an owner on the
/// model whose contributor derives from this class.
/// </remarks>
/// <typeparam name="TDeclaration">The contributor's declaration union.</typeparam>
/// <typeparam name="TDescriptor">Its descriptor, a record: the differ compares descriptors by value.</typeparam>
[Experimental(SchemaKitDiagnosticIds.ContributorContract)]
public abstract class SchemaContributor<TDeclaration, TDescriptor> : ISchemaContributor, IDeclarationSource
    where TDeclaration : class, ISchemaDeclaration<TDeclaration>
    where TDescriptor : class, ISchemaDescriptor
{
    /// <summary>
    /// Refuses a descriptor type that is not a record. C# cannot constrain a type argument to one,
    /// and a descriptor that compares by reference never equals its counterpart on the other side
    /// of a diff: every migration would drop and create the object.
    /// </summary>
    /// <param name="dependencies">The services a contributor is built from.</param>
    protected SchemaContributor(SchemaContributorDependencies dependencies)
    {
        ArgumentNullException.ThrowIfNull(dependencies);
        Dependencies = dependencies;
        ContributorAnswers.RequireRecord(GetType(), typeof(TDescriptor));
    }

    /// <summary>The services this contributor was built from.</summary>
    protected SchemaContributorDependencies Dependencies { get; }

    /// <inheritdoc />
    public string Owner => TDeclaration.OwnerId;

    /// <inheritdoc />
    public abstract SchemaPlacement Placement { get; }

    /// <inheritdoc cref="ISchemaContributor.Resolve" />
    protected abstract TDescriptor Resolve(TDeclaration declaration, TableResolver resolver);

    /// <summary>
    /// Whether an object of this contributor may name itself among its dependencies, as a
    /// <see cref="Dependency.SchemaObject" /> with its own owner, scope and name. A recursive
    /// function does, and says so here. A view that reads itself is refused by the database when
    /// it is created, so by default such a descriptor is refused where <c>Resolve</c> answers it.
    /// </summary>
    protected virtual bool MayNeedItself => false;

    /// <summary>
    /// Where an object stands among this contributor's own that one migration creates or drops:
    /// lower is created earlier and dropped later. It says nothing about another contributor's
    /// objects, and what an object needs goes before it. Without an answer the objects are created
    /// in the order of the model, which is the order of the stored keys.
    /// </summary>
    /// <remarks>
    /// For what costs the database less one way than the other, and never for what is right only
    /// one way: that is a <see cref="Dependency.SchemaObject" />. SQL Server builds a table's
    /// nonclustered indexes again when its clustered index is created after them or dropped ahead
    /// of them. That is why this member has a default where <c>Plan</c> and <c>ImpactOf</c> have
    /// none: a contributor that never heard of it writes a migration that is as right as before.
    /// </remarks>
    /// <param name="descriptor">The object.</param>
    protected virtual int OrderOf(TDescriptor descriptor) => 0;

    /// <inheritdoc cref="ISchemaContributor.Create" />
    protected abstract void Create(TDescriptor descriptor, SchemaSql sql);

    /// <inheritdoc cref="ISchemaContributor.Drop" />
    protected abstract void Drop(TDescriptor descriptor, SchemaSql sql);

    /// <inheritdoc cref="ISchemaContributor.Plan" />
    protected abstract SchemaChange Plan(TDescriptor from, TDescriptor to, SchemaSql sql);

    /// <inheritdoc cref="ISchemaContributor.ImpactOf" />
    protected abstract Impact ImpactOf(TDescriptor descriptor, BaseChange change);

    /// <inheritdoc cref="ISchemaContributor.Claims" />
    protected abstract IEnumerable<NameClaim> Claims(TDescriptor descriptor);

    /// <summary>
    /// What the database would refuse, or hold otherwise than the model says, of this
    /// contributor's objects in the context's own model as a whole: a rule of a table that no one
    /// declaration can be held to, such as a second clustered index on it beside EF Core's
    /// clustered primary key. Mandatory, like every member: a contributor with no such rule
    /// answers an empty list, and says so where it does.
    /// </summary>
    /// <remarks>
    /// Asked of the context's own model alone, wherever it stands in a diff, and by the verifier,
    /// with every object of the owner, each in the table it lands on: never of a snapshot, which
    /// is read as it is. A finding is a kind of <see cref="SchemaDiagnostic" /> the package derives,
    /// with an id of its own range: the kernel's are refused here.
    /// </remarks>
    /// <param name="model">The objects, and the relational model they land in.</param>
    /// <returns>Every finding at once, in the order of the objects. Empty where there is nothing to say.</returns>
    protected abstract IEnumerable<SchemaDiagnostic> Check(SchemaCheck<TDeclaration, TDescriptor> model);

    ISchemaDescriptor ISchemaContributor.Resolve(ISchemaObject declaration, SchemaResolver resolver)
    {
        ArgumentNullException.ThrowIfNull(resolver);

        // The kernel hands a declaration of an entity type the table it is resolved in. Without
        // one, it is a declaration that lands on no table, which this contributor's is not.
        var table = resolver as TableResolver
                    ?? throw new InvalidOperationException(SchemaKitStrings.TableContributorWithoutATable(GetType(), Owner));
        return ContributorAnswers.Resolved(this, Resolve(ContributorAnswers.Own<TDeclaration>(Owner, declaration), table), MayNeedItself);
    }

    void ISchemaContributor.Create(ISchemaDescriptor descriptor, SchemaSql sql)
    {
        ArgumentNullException.ThrowIfNull(sql);
        Create(ContributorAnswers.Own<TDescriptor>(Owner, descriptor), sql);
    }

    void ISchemaContributor.Drop(ISchemaDescriptor descriptor, SchemaSql sql)
    {
        ArgumentNullException.ThrowIfNull(sql);
        Drop(ContributorAnswers.Own<TDescriptor>(Owner, descriptor), sql);
    }

    SchemaChange ISchemaContributor.Plan(ISchemaDescriptor from, ISchemaDescriptor to, SchemaSql sql)
        => ContributorAnswers.Planned(this, to, sql, () => Plan(ContributorAnswers.Own<TDescriptor>(Owner, from), ContributorAnswers.Own<TDescriptor>(Owner, to), sql));

    Impact ISchemaContributor.ImpactOf(ISchemaDescriptor descriptor, BaseChange change)
    {
        ArgumentNullException.ThrowIfNull(change);
        return ImpactOf(ContributorAnswers.Own<TDescriptor>(Owner, descriptor), change)
               ?? throw new InvalidOperationException(SchemaKitStrings.ImpactReturnedNull(GetType()));
    }

    int ISchemaContributor.OrderOf(ISchemaDescriptor descriptor) => OrderOf(ContributorAnswers.Own<TDescriptor>(Owner, descriptor));

    IEnumerable<NameClaim> ISchemaContributor.Claims(ISchemaDescriptor descriptor)
        => Claims(ContributorAnswers.Own<TDescriptor>(Owner, descriptor))
           ?? throw new InvalidOperationException(SchemaKitStrings.ClaimsReturnedNull(GetType()));

    IReadOnlyList<SchemaDiagnostic> ISchemaContributor.Check(SchemaCheck<ISchemaObject, ISchemaDescriptor> model)
        => ContributorAnswers.Checked<TDeclaration, TDescriptor>(this, model, Check);

    bool IDeclarationSource.OfTheModel => false;

    IReadOnlyList<ISchemaObject> IDeclarationSource.Declarations(IReadOnlyEntityType entityType)
        => entityType.GetDeclarations<TDeclaration>();

    // The planner refuses an annotation of this owner on the model before it asks for its
    // declarations there (DeclaredObjects.Of): it has no table to be resolved in.
    IReadOnlyList<ISchemaObject> IDeclarationSource.Declarations(IReadOnlyModel model)
        => throw new System.Diagnostics.UnreachableException($"'{GetType().FullName}' resolves in a table and is not asked for the model's declarations.");
}
