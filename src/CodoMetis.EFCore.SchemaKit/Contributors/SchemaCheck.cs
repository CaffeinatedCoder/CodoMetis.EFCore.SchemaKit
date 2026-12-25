using System.Diagnostics.CodeAnalysis;
using CodoMetis.EFCore.SchemaKit.Infrastructure.Internal;
using Microsoft.EntityFrameworkCore.Metadata;

namespace CodoMetis.EFCore.SchemaKit;

/// <summary>
/// The context's own model as a contributor's <c>Check</c> reads it: every object of the
/// contributor's owner that the model lands, and the relational model, which has EF Core's own
/// keys, indexes and columns of the tables they land on. A class the kernel makes, so a member
/// added to it later breaks no contributor.
/// </summary>
/// <remarks>
/// <para>
/// It is the one moment at which a contributor sees the model as a whole, and it is asked of the
/// context's own model alone, on whichever side of a diff that model stands, and by the
/// verifier before it reads a database: where the kernel holds that model to its own rules,
/// such as a name taken twice (<c>SK1001</c>). A snapshot is never checked. It describes a
/// database that exists, or one that never did, and either way the way off it is a diff.
/// </para>
/// <para>
/// The objects are the planner's own reading of the model: one for each table a declaration
/// lands on (each table of a TPC hierarchy it lands on, the one table of a split entity that has
/// its columns), and one in no table for a declaration of the model.
/// </para>
/// </remarks>
/// <typeparam name="TDeclaration">The contributor's declaration union.</typeparam>
/// <typeparam name="TDescriptor">Its descriptor.</typeparam>
[Experimental(SchemaKitDiagnosticIds.ContributorContract)]
public sealed class SchemaCheck<TDeclaration, TDescriptor>
    where TDeclaration : class, ISchemaObject
    where TDescriptor : class, ISchemaDescriptor
{
    internal SchemaCheck(IReadOnlyList<CheckedObject<TDeclaration, TDescriptor>> objects, IRelationalModel model)
    {
        Objects = objects;
        Model = model;
    }

    /// <summary>Every object of the contributor's owner that the model lands, in the order of the model.</summary>
    public IReadOnlyList<CheckedObject<TDeclaration, TDescriptor>> Objects { get; }

    /// <summary>
    /// The context's own model, as the relational model of its design-time model: EF Core's
    /// tables with their keys, indexes and columns, and the provider's annotations on them.
    /// </summary>
    public IRelationalModel Model { get; }
}

/// <summary>One object of a contributor's owner, as the context's own model lands it.</summary>
/// <typeparam name="TDeclaration">The contributor's declaration union.</typeparam>
/// <typeparam name="TDescriptor">Its descriptor.</typeparam>
[Experimental(SchemaKitDiagnosticIds.ContributorContract)]
public sealed class CheckedObject<TDeclaration, TDescriptor>
    where TDeclaration : class, ISchemaObject
    where TDescriptor : class, ISchemaDescriptor
{
    internal CheckedObject(TDeclaration declaration, TDescriptor descriptor, ITable? table, string description)
    {
        Declaration = declaration;
        Descriptor = descriptor;
        Table = table;
        Description = description;
    }

    /// <summary>The declaration, as it is stored: a lambda is bound by now, and its SQL is segments.</summary>
    public TDeclaration Declaration { get; }

    /// <summary>The object, as the contributor's <c>Resolve</c> answered it for <see cref="Table" />.</summary>
    public TDescriptor Descriptor { get; }

    /// <summary>The table the object is in, or null for a declaration of the model, which is in none.</summary>
    public ITable? Table { get; }

    /// <summary>
    /// What a finding calls the object, as the kernel's own findings do: its owner, its kind, its
    /// name and where it is declared, an entity type by its full name, such as
    /// <c>SqlServer.Index clustered 'CX_invoices' on Shop.Invoice</c>.
    /// </summary>
    public string Description { get; }

    /// <inheritdoc />
    public override string ToString() => Description;
}
