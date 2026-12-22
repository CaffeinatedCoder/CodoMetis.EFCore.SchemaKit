using System.Text.Json;
using CodoMetis.EFCore.SchemaKit.PostgreSQL.Internal;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata;

namespace CodoMetis.EFCore.SchemaKit.PostgreSQL.Legacy.Internal;

/// <summary>
/// Reads the temporal constraints <c>EFCore.ComplexIndexes.PostgreSQL</c> 5.x stored on an entity
/// type: the annotation <c>CustomTemporal:Constraints</c>, a JSON list written by
/// <c>HasTemporalConstraint</c> (#18).
/// </summary>
/// <remarks>
/// <para>
/// The format is 5.x's and is finished: <c>keys</c>, a list of property paths, <c>period</c>, a
/// property path, and <c>name</c>, left out when it was null. This file changes only when a 5.x
/// snapshot is found that it reads wrongly.
/// </para>
/// <para>
/// A constraint is read into <see cref="ComplexIndexes5xTemporalConstraint" />, which no model
/// declares: the first migration after the move drops it, and what the model declares in its
/// place is created by its own owner, EF Core for a key <c>WithoutOverlaps()</c>.
/// </para>
/// <para>
/// Where what was stored cannot be read as 5.x read it, the snapshot is refused by name: the
/// constraint is in the database, and left out it would never be dropped, so the key that takes
/// its place would fail at apply on its name.
/// </para>
/// </remarks>
internal sealed class ComplexIndexes5xTemporalReader : LegacyDeclarationReader<ComplexIndexes5xTemporalConstraint>
{
    /// <summary>5.x's <c>NpgsqlTemporalAnnotations.Constraints</c>.</summary>
    public const string AnnotationName = "CustomTemporal:Constraints";

    public override string Annotation => AnnotationName;

    protected override IEnumerable<ComplexIndexes5xTemporalConstraint> Read(IReadOnlyEntityType entityType, string value)
    {
        // 5.x read an empty annotation, and an empty list, as no constraints.
        if (value.Length == 0) return [];

        var entity = entityType.ShortName();

        JsonDocument document;
        try
        {
            document = JsonDocument.Parse(value);
        }
        catch (JsonException exception)
        {
            throw new InvalidOperationException(PgStrings.LegacyTemporalUnreadable(entity, exception.Message), exception);
        }

        using (document)
        {
            if (document.RootElement.ValueKind != JsonValueKind.Array)
                throw new InvalidOperationException(PgStrings.LegacyTemporalUnreadable(entity, "it is not a list"));

            if (document.RootElement.GetArrayLength() == 0) return [];

            // As an exclusion constraint: from 5.5.0 on 5.x copied one on a TPC type into the table
            // of every type derived from it, under the names a declaration lands with here, and
            // before that it kept it in the declaring type's table alone (#554, measured with the
            // published 5.6.0, which creates the copies for a snapshot from before).
            if (entityType.GetMappingStrategy() == RelationalAnnotationNames.TpcMappingStrategy
                && entityType.GetDirectlyDerivedTypes().Any()
                && ComplexIndexes5xExclusionReader.RenderingVersion(entityType.Model) < ComplexIndexes5xExclusionReader.CopiesOnEveryTable)
                throw new InvalidOperationException(PgStrings.LegacyTemporalOnTpcRootBeforeCopies(entity));

            return [.. document.RootElement.EnumerateArray().Select(constraint => ReadConstraint(entity, constraint))];
        }
    }

    private static ComplexIndexes5xTemporalConstraint ReadConstraint(string entity, JsonElement json)
    {
        if (json.ValueKind != JsonValueKind.Object)
            throw new InvalidOperationException(PgStrings.LegacyTemporalUnreadable(entity, "a constraint is not an object"));

        List<string>? keys = null;
        string? period = null, name = null;

        // Every property is one 5.x wrote, or the constraint is not read.
        foreach (var property in json.EnumerateObject())
        {
            switch (property.Name)
            {
                case "keys" when property.Value.ValueKind == JsonValueKind.Array:
                    keys = [.. property.Value.EnumerateArray().Select(key => key.ValueKind == JsonValueKind.String && key.GetString() is { Length: > 0 } path
                        ? path
                        : throw new InvalidOperationException(PgStrings.LegacyTemporalUnreadable(entity, "a key is not a property path")))];
                    break;
                case "period" when property.Value.ValueKind == JsonValueKind.String:
                    period = property.Value.GetString();
                    break;
                case "name" when property.Value.ValueKind is JsonValueKind.String or JsonValueKind.Null:
                    name = property.Value.GetString();
                    break;
                default:
                    throw new InvalidOperationException(PgStrings.LegacyTemporalUnreadable(entity, $"a constraint holds '{property.Name}' as {property.Value.ValueKind}"));
            }
        }

        // 5.x's HasTemporalConstraint refused both where it was called; a snapshot that holds
        // either was edited by hand, and says no constraint the database could hold.
        if (keys is not { Count: > 0 })
            throw new InvalidOperationException(PgStrings.LegacyTemporalUnreadable(entity, "a constraint has no keys"));
        if (period is not { Length: > 0 })
            throw new InvalidOperationException(PgStrings.LegacyTemporalUnreadable(entity, "a constraint has no period"));
        if (keys.Contains(period, StringComparer.Ordinal))
            throw new InvalidOperationException(PgStrings.LegacyTemporalUnreadable(entity, $"the period '{period}' is among the keys"));

        return new ComplexIndexes5xTemporalConstraint([.. keys], period) { Name = name };
    }
}
