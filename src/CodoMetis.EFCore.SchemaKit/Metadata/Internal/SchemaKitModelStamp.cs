using System.Runtime.CompilerServices;
using CodoMetis.EFCore.SchemaKit.Infrastructure.Internal;
using Microsoft.EntityFrameworkCore.Metadata;

namespace CodoMetis.EFCore.SchemaKit.Metadata.Internal;

/// <summary>
/// The mark <c>UseSchemaKit()</c> leaves on a model when it is created. A declaration API calls
/// <see cref="Require(IReadOnlyModel, string, string, Type)" /> before it stores anything, so a model that declares a SchemaKit object
/// without the wiring fails in <c>OnModelCreating</c>, on every path, instead of scaffolding and
/// applying without the object.
/// </summary>
/// <remarks>
/// The annotation is written into model snapshots, as <c>Relational:MaxIdentifierLength</c> is, so
/// its name and value are permanent from 11.0.0 and the value never changes with the package
/// version: a changing value would rewrite every consumer's snapshot on upgrade.
/// <para>
/// Which owners the context can render is kept beside the model and not on it (#113). It differs
/// with the packages a context registers, so as an annotation it would be written into the snapshot
/// and move with them. It is needed only while the model is configured, and a snapshot's model,
/// which declares nothing, has none.
/// </para>
/// </remarks>
internal static class SchemaKitModelStamp
{
    public const string Annotation = "CodoMetis:SchemaKit";
    public const string Value = "1";

    private static readonly ConditionalWeakTable<object, HashSet<(string Owner, bool OfTheModel)>> Owners = new();

    /// <summary>
    /// Stamps a model, with the owners the context has a contributor for and where each one's
    /// declarations belong: on the model, or on an entity type.
    /// </summary>
    public static void Stamp(IMutableModel model, IEnumerable<(string Owner, bool OfTheModel)> owners)
    {
        model.SetAnnotation(Annotation, Value);
        Owners.AddOrUpdate(model, [.. owners]);
    }

    /// <param name="model">The model being configured.</param>
    /// <param name="declaring">What declares, for the message: an entity type's display name.</param>
    public static void Require(IReadOnlyModel model, string declaring)
    {
        if (model.FindAnnotation(Annotation) is null)
            throw new InvalidOperationException(SchemaKitStrings.NotWired(declaring));
    }

    /// <summary>Requires the stamp for what is no declaration: the acknowledgement of a drop (#479).</summary>
    public static void RequireWired(IReadOnlyModel model)
    {
        if (model.FindAnnotation(Annotation) is null)
            throw new InvalidOperationException(SchemaKitStrings.AcknowledgedWithoutSchemaKit);
    }

    /// <summary>
    /// Requires the stamp and a contributor for the declaration's owner. The kernel's
    /// <c>UseSchemaKit()</c> alone stamps a model and renders nothing: without this the declaration
    /// was stored and the refusal came at the first diff.
    /// </summary>
    /// <param name="model">The model being configured.</param>
    /// <param name="declaring">What declares, for the message: an entity type's display name.</param>
    /// <param name="owner">The declaration's owner.</param>
    /// <param name="declaration">The declaration's type, whose assembly is the package to register.</param>
    public static void Require(IReadOnlyModel model, string declaring, string owner, Type declaration)
    {
        Require(model, declaring);
        if (!Owners.TryGetValue(model, out var owners) || !owners.Any(registered => registered.Owner == owner))
            throw new InvalidOperationException(SchemaKitStrings.NotWiredForOwner(
                declaring, owner, declaration, declaration.Assembly.GetName().Name ?? declaration.Assembly.ToString()));
    }

    /// <summary>
    /// Requires a contributor for the declaration's owner, as the overload without a place does,
    /// and that the contributor takes its declarations where this one is written (#444): on the
    /// model for a <see cref="ModelSchemaContributor{TDeclaration, TDescriptor}" />, on an entity
    /// type for a <see cref="SchemaContributor{TDeclaration, TDescriptor}" />. Stored in the other
    /// place, the declaration would be resolved by a contributor that cannot: one of the model's
    /// handed a table, one of a table's handed none.
    /// </summary>
    /// <param name="model">The model being configured.</param>
    /// <param name="declaring">What declares, for the message: an entity type's display name, or the model.</param>
    /// <param name="owner">The declaration's owner.</param>
    /// <param name="declaration">The declaration's type.</param>
    /// <param name="onTheModel">Whether the declaration is written on the model.</param>
    public static void Require(IReadOnlyModel model, string declaring, string owner, Type declaration, bool onTheModel)
    {
        Require(model, declaring, owner, declaration);

        // An owner registered in both places is two contributors, which the registry refuses at
        // the first diff, naming both; here either place is taken.
        if (!Owners.TryGetValue(model, out var owners) || !owners.Contains((owner, onTheModel)))
            throw new InvalidOperationException(onTheModel
                ? SchemaKitStrings.TableOwnerOnTheModel(owner, declaration)
                : SchemaKitStrings.ModelOwnerOnAnEntityType(declaring, owner, declaration));
    }
}
