using System.Diagnostics.CodeAnalysis;
using CodoMetis.EFCore.SchemaKit.Contributors.Internal;
using CodoMetis.EFCore.SchemaKit.Infrastructure.Internal;
using CodoMetis.EFCore.SchemaKit.Migrations.Internal;
using Microsoft.EntityFrameworkCore.Metadata;

namespace CodoMetis.EFCore.SchemaKit;

/// <summary>
/// The base a contributor of objects of the model derives from: objects of a schema or of the
/// database, which belong to no table and are declared on the model
/// (<see cref="IModelSchemaObject" />). It is
/// <see cref="SchemaContributor{TDeclaration, TDescriptor}" /> but for what <c>Resolve</c> is
/// handed: a <see cref="SchemaResolver" />, which has no table and no column to ask for.
/// </summary>
/// <remarks>
/// <para>
/// Its descriptors are of a schema or of the database: one that says it is in a table is refused
/// where <c>Resolve</c> answers it. Which of the two base classes a contributor derives from
/// decides where its owner can be declared: <c>Declare</c> refuses an owner on an entity type whose
/// contributor derives from this class, and a snapshot that holds such an annotation on an entity
/// type is refused at the diff.
/// </para>
/// <para>
/// A declaration of the model is one object, in no table, on either side of a diff (#445): a
/// declaration that would be one per table hung on the root of a TPC hierarchy is one here. The
/// planner's rules hold for it as for any object, and two more for the context's own model: two
/// declarations that resolve to equal descriptors, as one that leaves its schema unsaid and one
/// that names the schema it is then in do, are one object declared twice; and two that resolve to
/// one scope and name and are not one object, as two overloads of a function, are refused, since
/// the planner and a dependency tell objects apart by their scope and name and by nothing else.
/// </para>
/// <para>
/// Two spellings of a type in a signature that the database takes for one, such as
/// <c>integer</c> and <c>int4</c>, are the contributor's to make one: the descriptor holds the
/// database's own spelling, or <c>Resolve</c> refuses one that is not it. The kernel does not know a
/// database's types.
/// </para>
/// </remarks>
/// <typeparam name="TDeclaration">The contributor's declaration union, of the model's.</typeparam>
/// <typeparam name="TDescriptor">Its descriptor, a record: the differ compares descriptors by value.</typeparam>
[Experimental(SchemaKitDiagnosticIds.ContributorContract)]
public abstract class ModelSchemaContributor<TDeclaration, TDescriptor> : ISchemaContributor, IDeclarationSource
    where TDeclaration : class, ISchemaDeclaration<TDeclaration>, IModelSchemaObject
    where TDescriptor : class, ISchemaDescriptor
{
    /// <summary>Refuses a descriptor type that is not a record, as <see cref="SchemaContributor{TDeclaration, TDescriptor}" /> does.</summary>
    /// <param name="dependencies">The services a contributor is built from.</param>
    protected ModelSchemaContributor(SchemaContributorDependencies dependencies)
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

    /// <summary>
    /// Turns a declaration of the model into what the database will hold, for one side of a diff.
    /// An object without a schema is in <see cref="SchemaResolver.DefaultSchema" />.
    /// </summary>
    /// <param name="declaration">The declaration.</param>
    /// <param name="resolver">The dialect and the schema an object without one is in. It has no table.</param>
    protected abstract TDescriptor Resolve(TDeclaration declaration, SchemaResolver resolver);

    /// <inheritdoc cref="SchemaContributor{TDeclaration, TDescriptor}.MayNeedItself" />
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

    /// <inheritdoc cref="SchemaContributor{TDeclaration, TDescriptor}.Check" />
    /// <remarks>
    /// Its objects are in no table: <see cref="CheckedObject{TDeclaration, TDescriptor}.Table" />
    /// is null for each, and the relational model is the whole of what the model holds beside them.
    /// </remarks>
    protected abstract IEnumerable<SchemaDiagnostic> Check(SchemaCheck<TDeclaration, TDescriptor> model);

    ISchemaDescriptor ISchemaContributor.Resolve(ISchemaObject declaration, SchemaResolver resolver)
    {
        ArgumentNullException.ThrowIfNull(resolver);
        var descriptor = ContributorAnswers.Resolved(this, Resolve(ContributorAnswers.Own<TDeclaration>(Owner, declaration), resolver), MayNeedItself);

        // An object of the model is on no table. In a table's scope it would be matched, named and
        // dropped as an object of that table, which the model does not say it is.
        if (descriptor.Scope is SchemaScope.Table)
            throw new InvalidOperationException(SchemaKitStrings.ModelDescriptorInATable(GetType(), descriptor.Name));

        return descriptor;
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

    bool IDeclarationSource.OfTheModel => true;

    // The planner refuses an annotation of this owner on an entity type before it asks for its
    // declarations there (DeclaredObjects.Of). It reads them as the store does, so that the
    // refusal is what keeps such a declaration from being resolved in the entity type's table.
    IReadOnlyList<ISchemaObject> IDeclarationSource.Declarations(IReadOnlyEntityType entityType)
        => entityType.GetDeclarations<TDeclaration>();

    IReadOnlyList<ISchemaObject> IDeclarationSource.Declarations(IReadOnlyModel model)
        => model.GetDeclarations<TDeclaration>();
}
