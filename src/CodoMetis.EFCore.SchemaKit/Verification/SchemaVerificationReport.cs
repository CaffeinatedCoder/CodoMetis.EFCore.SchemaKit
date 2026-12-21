using CodoMetis.EFCore.SchemaKit.Infrastructure.Internal;

namespace CodoMetis.EFCore.SchemaKit;

// What a consumer reads after asking whether the database holds what the model declares. Like the
// diagnostics these carry no experimental mark: they are read, not implemented, and they hold
// text only, so they expose nothing of the marked contract.

/// <summary>
/// What the database holds of one declared object, as its catalog states it.
/// </summary>
/// <remarks>
/// Only <see cref="Present" /> says the object is there as declared. <see cref="Unverifiable" />
/// is an answer of its own and never a clean one: nothing could say.
/// </remarks>
public closed record CatalogFinding
{
    /// <summary>The object is there, and everything the catalog states about it is what the model declares.</summary>
    public sealed record Present : CatalogFinding;

    /// <summary>The database has no object of this kind under this name on this table.</summary>
    public sealed record Missing : CatalogFinding;

    /// <summary>The object is there and is not the one the model declares.</summary>
    public sealed record Different : CatalogFinding
    {
        /// <param name="facets">What differs. At least one.</param>
        public Different(ValueList<CatalogDifference> facets)
        {
            if (facets.Count == 0) throw new ArgumentException(SchemaKitStrings.DifferentWithoutAFacet, nameof(facets));
            Facets = facets;
        }

        /// <summary>What differs, each with what the model declares and what the database holds.</summary>
        public ValueList<CatalogDifference> Facets { get; }
    }

    /// <summary>
    /// Nothing could say whether the object is there as declared: the kind has no probe, the
    /// role may not read the catalog, or a part of the object cannot be compared.
    /// </summary>
    public sealed record Unverifiable : CatalogFinding
    {
        /// <param name="reason">Why, in words a person reads.</param>
        public Unverifiable(string reason)
        {
            ArgumentException.ThrowIfNullOrWhiteSpace(reason);
            Reason = reason;
        }

        /// <summary>Why, in words a person reads.</summary>
        public string Reason { get; }
    }

    /// <summary>The finding in words.</summary>
    public sealed override string ToString() => this switch
    {
        Present                  => "present",
        Missing                  => "missing",
        Different different      => "different: " + string.Join("; ", different.Facets),
        Unverifiable unverifiable => "unverifiable: " + unverifiable.Reason,
    };
}

/// <summary>One thing about an object that the database holds otherwise than the model declares it.</summary>
/// <param name="Facet">What differs, such as <c>keys</c> or <c>uniqueness</c>. The provider's word, for a person.</param>
/// <param name="Declared">What the model declares.</param>
/// <param name="Found">What the database holds.</param>
public sealed record CatalogDifference(string Facet, string Declared, string Found)
{
    /// <inheritdoc />
    public override string ToString() => $"{Facet} is {Found}, declared {Declared}";
}

/// <summary>One declared object and what the database holds of it.</summary>
/// <param name="EntityType">
/// The entity type the declaration is on, or null for a declaration of the model, an object of a
/// schema or of the database that is on no entity type.
/// </param>
/// <param name="Owner">The owner of the declaration, which says what kind of object it is: <c>Pg.Index</c>.</param>
/// <param name="Kind">The declaration's kind among its owner's: <c>btree</c>.</param>
/// <param name="Name">The object's name as the database has it, with its schema where the model states one.</param>
/// <param name="Table">The table the object is on, with its schema where the model states one, or null for an object that belongs to no table.</param>
/// <param name="Finding">What the database holds.</param>
public sealed record VerifiedObject(string? EntityType, string Owner, string Kind, string Name, string? Table, CatalogFinding Finding)
{
    /// <inheritdoc />
    public override string ToString()
        => Table is null ? $"{Owner} '{Name}' of {EntityType ?? "the model"}: {Finding}" : $"{Owner} '{Name}' on {Table} of {EntityType ?? "the model"}: {Finding}";
}

/// <summary>How a database is verified.</summary>
public sealed record SchemaVerificationOptions
{
    /// <summary>
    /// True to read only. By default a provider may write what it rolls back again, to have the
    /// database say what a declared expression or condition is; that needs a database that takes
    /// writes. No object is left of it, but a database may keep that its session or its
    /// transaction wrote, and refuse something for it afterwards; what that is, the provider's
    /// package says. With this set nothing is written, and an object that could be compared
    /// only that way is <see cref="CatalogFinding.Unverifiable" />.
    /// </summary>
    public bool ReadOnly { get; init; }
}

/// <summary>
/// What the database holds of every object a context's model declares with SchemaKit, read from
/// the database's catalog and not from its migrations history: it says what is there, whatever
/// applied the migrations.
/// </summary>
public sealed class SchemaVerificationReport
{
    internal SchemaVerificationReport(IReadOnlyList<VerifiedObject> objects) => Objects = objects;

    /// <summary>
    /// Every declared object, in the order of the model. A declaration that lands on several
    /// tables, as one on a type mapped with TPC does, is an object in each.
    /// </summary>
    public IReadOnlyList<VerifiedObject> Objects { get; }

    /// <summary>
    /// Whether every declared object is <see cref="CatalogFinding.Present" />. False as soon as
    /// one is missing, different or could not be verified.
    /// </summary>
    public bool IsClean => Objects.All(verified => verified.Finding is CatalogFinding.Present);

    /// <summary>The objects that are not <see cref="CatalogFinding.Present" />: what stands between this report and a clean one.</summary>
    public IEnumerable<VerifiedObject> NotPresent => Objects.Where(verified => verified.Finding is not CatalogFinding.Present);

    /// <summary>One line for each object.</summary>
    public override string ToString() => string.Join(Environment.NewLine, Objects);
}
