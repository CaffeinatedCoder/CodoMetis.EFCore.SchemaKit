using CodoMetis.EFCore.SchemaKit.Metadata.Internal;
using CodoMetis.EFCore.SchemaKit.Migrations.Internal;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace CodoMetis.EFCore.SchemaKit;

/// <summary>What a model says of its tables that is no declaration.</summary>
public static class SchemaKitEntityTypeBuilderExtensions
{
    /// <summary>
    /// Says that objects <c>EFCore.ComplexIndexes</c> 5.x declared on the entity type are meant to
    /// go: indexes, exclusion constraints and temporal constraints, each by the name it has in the
    /// database.
    /// </summary>
    /// <remarks>
    /// <para>
    /// The first migration after the move from 5.x drops what 5.x declared and the model does not
    /// declare any more. While nothing of an object's name is left on its table, that migration is
    /// refused, since a declaration that was forgotten looks the same. The refusal prints this
    /// call for every such object.
    /// </para>
    /// <para>
    /// It covers every table of the entity type: the tables an entity is split over, those of the
    /// types derived from one mapped with TPC, and those of the types it owns. A name that is
    /// acknowledged and not dropped does nothing.
    /// </para>
    /// <para>
    /// The call is read while a migration is made from a snapshot that still holds 5.x's format,
    /// and for nothing else. It is not written into the snapshot, and it can be deleted once the
    /// migration is there.
    /// </para>
    /// </remarks>
    /// <param name="builder">The entity type's builder.</param>
    /// <param name="names">The objects' names, spelled as the database has them.</param>
    /// <returns>The same builder.</returns>
    /// <exception cref="ArgumentException">There is no name, or one is empty.</exception>
    /// <exception cref="InvalidOperationException">The context's options have no <c>UseSchemaKit()</c>.</exception>
    public static EntityTypeBuilder AcknowledgeLegacyDrop(this EntityTypeBuilder builder, params string[] names)
    {
        ArgumentNullException.ThrowIfNull(builder);
        ArgumentNullException.ThrowIfNull(names);
        if (names.Length == 0) throw new ArgumentException("Name the objects that are meant to go.", nameof(names));
        foreach (var name in names) ArgumentException.ThrowIfNullOrWhiteSpace(name, nameof(names));

        SchemaKitModelStamp.RequireWired(builder.Metadata.Model);
        LegacyDrops.Acknowledge(builder.Metadata, names);
        return builder;
    }
}
