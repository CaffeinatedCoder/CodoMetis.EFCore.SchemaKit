using System.Text.Json;
using System.Text.RegularExpressions;
using CodoMetis.EFCore.SchemaKit.PostgreSQL.Internal;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata;

namespace CodoMetis.EFCore.SchemaKit.PostgreSQL.Legacy.Internal;

/// <summary>
/// Reads the exclusion constraints <c>EFCore.ComplexIndexes.PostgreSQL</c> 5.x stored on an entity
/// type: the annotation <c>CustomExclusion:Constraints</c>, a JSON list written by
/// <c>HasExclusionConstraint</c>.
/// </summary>
/// <remarks>
/// <para>
/// The format is 5.x's and is finished: <c>parts</c> (each a <c>path</c> or an <c>expr</c>, and
/// its <c>op</c>), <c>method</c>, <c>filter</c>, <c>name</c>, <c>deferrable</c>,
/// <c>initiallyDeferred</c>. 5.x left out what was null and a deferral that was false. This file
/// changes only when a 5.x snapshot is found that it reads wrongly.
/// </para>
/// <para>
/// A constraint is read into the <see cref="PgExclusion" /> that declares the same object, and
/// resolved by the rules a declaration is resolved by, not by 5.x's. For what is read here the two
/// agree on the object: a path is its property's column, a filter's <c>{Path}</c> is that column,
/// and a default name is <c>EX_{table}_{columns}</c> with an expression's letters and digits.
/// They differ in how a name is written (5.x quoted every one), which is not a difference in the
/// database. The fixture scaffolded by the published 5.6.0 holds that: its snapshot against the
/// same model declared here is no operations, and the catalog is the same
/// (<c>LegacyHandoverTests</c>).
/// </para>
/// <para>
/// Where the rules do not agree, or <see cref="PgExclusion" /> cannot say what 5.x stored, the
/// constraint is refused by name. It is in the database: left out, it would be created a second
/// time by the next migration, and never dropped by one that removes it from the model.
/// </para>
/// </remarks>
internal sealed partial class ComplexIndexes5xExclusionReader : LegacyDeclarationReader<PgExclusion>
{
    /// <summary>5.x's <c>NpgsqlExclusionAnnotations.Constraints</c>.</summary>
    public const string AnnotationName = "CustomExclusion:Constraints";

    public override string Annotation => AnnotationName;

    // 5.x's own reading of its version: a snapshot without the annotation is of the first.
    private const string RenderingVersionAnnotation = "CustomIndex:RenderingVersion";

    internal const int CopiesOnEveryTable = 3;

    internal static int RenderingVersion(IReadOnlyModel model) => model.FindAnnotation(RenderingVersionAnnotation)?.Value is int version ? version : 1;

    protected override IEnumerable<PgExclusion> Read(IReadOnlyEntityType entityType, string value)
    {
        // 5.x read an empty annotation as no constraints, and so it is here.
        if (value.Length == 0) return [];

        var entity = entityType.ShortName();

        JsonDocument document;
        try
        {
            document = JsonDocument.Parse(value);
        }
        catch (JsonException exception)
        {
            throw new InvalidOperationException(PgStrings.LegacyExclusionUnreadable(entity, exception.Message), exception);
        }

        using (document)
        {
            if (document.RootElement.ValueKind != JsonValueKind.Array)
                throw new InvalidOperationException(PgStrings.LegacyExclusionUnreadable(entity, "it is not a list"));

            // A list without an entry holds no constraint, whatever the entity type is mapped as:
            // the kernel's own guard reads it so, and an empty annotation is read so above (#171).
            if (document.RootElement.GetArrayLength() == 0) return [];

            // From its third rendering version on (5.5.0), 5.x gave every table of a TPC hierarchy
            // its copy of a constraint declared on a type above it, under names it derived per
            // table. A declaration lands the same way, under the same names (#118), so such a
            // constraint is read as any other. Before that version the constraint is in the
            // declaring type's own table alone: read as a declaration it would say the derived
            // types' tables hold copies that are not there, and the first migration after the
            // move would try to drop them or never create them.
            if (entityType.GetMappingStrategy() == RelationalAnnotationNames.TpcMappingStrategy
                && entityType.GetDirectlyDerivedTypes().Any()
                && RenderingVersion(entityType.Model) < CopiesOnEveryTable)
                throw new InvalidOperationException(PgStrings.LegacyExclusionOnTpcRootBeforeCopies(entity));

            return [.. document.RootElement.EnumerateArray().Select(constraint => SameMembers(entityType, ReadConstraint(entity, constraint)))];
        }
    }

    // The second rendering version (5.4.0) wrote a member of a JSON document as Npgsql's queries do.
    private const int AsTheQueriesWrite = 2;

    /// <summary>
    /// Refuses a constraint that reads a member of a JSON document which 5.x wrote otherwise than
    /// a path resolves to here (issue 225). Both sides of the handover go through one resolver,
    /// so the diff would be empty while the constraint in the database says something else.
    /// </summary>
    /// <remarks>
    /// <para>
    /// 5.x pinned a filter to its first rendering whatever the snapshot's version: a member is
    /// its text, unless the current rendering casts it (a number, a boolean, a uuid, an enum),
    /// which it then took. A string is text on both sides. What is left differs: a
    /// <c>bytea</c> member is decoded here and was base64 text there, and a collection is JSON
    /// here and was text there. A date or a time was text there and is refused here by the
    /// constraint itself, when it is resolved.
    /// </para>
    /// <para>
    /// An element followed the snapshot's version, as an index's key did: before 5.4.0 every
    /// member was text, step by step.
    /// </para>
    /// </remarks>
    private static PgExclusion SameMembers(IReadOnlyEntityType entityType, PgExclusion constraint)
    {
        var entity = entityType.ShortName();
        var described = constraint.Name ?? "one without a name";

        IEnumerable<ExclusionElement> elements = constraint switch
        {
            PgExclusion.Gist gist     => gist.Elements,
            PgExclusion.SpGist spGist => [spGist.Element],
            _                         => [],
        };

        if (RenderingVersion(entityType.Model) < AsTheQueriesWrite)
        {
            foreach (var path in elements.SelectMany(element => PgJsonMembers.PathsOf(element.Target)))
            {
                if (ComplexIndexes5xIndexes.MemberOf(entityType, path) is not null)
                    throw new InvalidOperationException(PgStrings.LegacyExclusionMemberBeforeQueries(entity, described, path));
            }
        }

        foreach (var path in constraint.Where is { } where ? PgJsonMembers.PathsOf(where.Template) : [])
        {
            if (ComplexIndexes5xIndexes.MemberOf(entityType, path) is not { } member) continue;

            var type = Nullable.GetUnderlyingType(member.ClrType) ?? member.ClrType;
            var what = member.IsPrimitiveCollection ? "a collection"
                : type == typeof(byte[]) ? "binary data"
                : type == typeof(JsonDocument) || type == typeof(JsonElement) ? "JSON"
                : null;

            if (what is not null)
                throw new InvalidOperationException(PgStrings.LegacyExclusionFilterMemberAsText(entity, described, path, what));
        }

        return constraint;
    }

    private static PgExclusion ReadConstraint(string entity, JsonElement json)
    {
        if (json.ValueKind != JsonValueKind.Object)
            throw new InvalidOperationException(PgStrings.LegacyExclusionUnreadable(entity, "a constraint is not an object"));

        // For a part that is refused, whichever of the two comes first in the text.
        var constraint = json.TryGetProperty("name", out var named) && named.ValueKind == JsonValueKind.String ? named.GetString()! : "one without a name";

        string? method = null, filter = null, name = null;
        bool deferrable = false, initiallyDeferred = false;
        List<ExclusionElement>? elements = null;

        // Every property is one 5.x wrote, or the constraint is not read: a property passed over
        // is a part of the constraint that is in the database and not in what is compared.
        foreach (var property in json.EnumerateObject())
        {
            switch (property.Name)
            {
                case "parts" when property.Value.ValueKind == JsonValueKind.Array:
                    elements = [.. property.Value.EnumerateArray().Select(part => ReadPart(entity, constraint, part))];
                    break;
                case "method":
                    method = Text(entity, property);
                    break;
                case "filter":
                    filter = Text(entity, property);
                    break;
                case "name":
                    name = Text(entity, property);
                    break;
                case "deferrable":
                    deferrable = Flag(entity, property);
                    break;
                case "initiallyDeferred":
                    initiallyDeferred = Flag(entity, property);
                    break;
                default:
                    throw new InvalidOperationException(PgStrings.LegacyExclusionUnreadable(entity, $"a constraint holds '{property.Name}'"));
            }
        }

        if (elements is not { Count: > 0 })
            throw new InvalidOperationException(PgStrings.LegacyExclusionUnreadable(entity, "a constraint has no parts"));

        var described = name ?? string.Join(", ", elements.Select(element => element.Target switch
        {
            KeyTarget.Column column     => column.Path,
            KeyTarget.Template template => template.Sql.ToString(),
        }));

        // The record refuses it too, as a declaration nobody should write. Here it is a constraint
        // that exists, so the message says how to get off it.
        if (elements.TrueForAll(element => element.Operator == ExclusionOperator.Equal))
            throw new InvalidOperationException(PgStrings.LegacyExclusionOfEqualityOnly(entity, described));

        // 5.x wrote the method after USING as it was given, and PostgreSQL folds its case.
        PgExclusion read = (method ?? "gist").ToLowerInvariant() switch
        {
            "gist"                            => new PgExclusion.Gist([.. elements]),
            "spgist" when elements.Count == 1 => new PgExclusion.SpGist(elements[0]),
            _                                 => throw new InvalidOperationException(PgStrings.LegacyExclusionMethod(entity, described, method!)),
        };

        return read with
        {
            // The epoch whose rules were measured against 5.x's, whatever a new declaration carries by then.
            Epoch = 1,
            Name = name,
            // Whether 5.x translated the filter from a lambda or took it as text, its format does not
            // say. As text it may name a column outside a placeholder, so that is what it is read as.
            Where = filter is null ? null : new Predicate(SqlTemplate.Raw(filter)),

            // 5.x wrote INITIALLY DEFERRED only for a deferrable constraint.
            Deferral = (deferrable, initiallyDeferred) switch
            {
                (true, true)  => Deferral.InitiallyDeferred,
                (true, false) => Deferral.InitiallyImmediate,
                _             => Deferral.NotDeferrable,
            },
        };
    }

    private static ExclusionElement ReadPart(string entity, string constraint, JsonElement json)
    {
        if (json.ValueKind != JsonValueKind.Object)
            throw new InvalidOperationException(PgStrings.LegacyExclusionUnreadable(entity, "a part is not an object"));

        string? path = null, expression = null, op = null;
        foreach (var property in json.EnumerateObject())
        {
            switch (property.Name)
            {
                case "path":
                    path = Text(entity, property);
                    break;
                case "expr":
                    expression = Text(entity, property);
                    break;
                case "op":
                    op = Text(entity, property);
                    break;
                default:
                    throw new InvalidOperationException(PgStrings.LegacyExclusionUnreadable(entity, $"a part holds '{property.Name}'"));
            }
        }

        // 5.x emitted an expression as it was written, in parentheses. It holds no placeholder: a
        // brace outside a literal is not SQL, so no constraint in a database has one. It is SQL
        // written by hand, whole.
        KeyTarget target = (path, expression) switch
        {
            ({ Length: > 0 }, null) => new KeyTarget.Column(path),
            (null, { Length: > 0 }) => new KeyTarget.Template(SqlTemplate.Of([new SqlSegment.Raw(expression)])),
            _                       => throw new InvalidOperationException(PgStrings.LegacyExclusionUnreadable(entity, "a part needs exactly one of 'path' and 'expr'")),
        };

        if (string.IsNullOrWhiteSpace(op))
            throw new InvalidOperationException(PgStrings.LegacyExclusionUnreadable(entity, "a part has no 'op'"));

        return new ExclusionElement(target, new ExclusionOperator(
            OperatorOf(op) ?? throw new InvalidOperationException(PgStrings.LegacyExclusionOperator(entity, constraint, op))));
    }

    /// <summary>
    /// The operator 5.x wrote behind <c>WITH</c> as it was given, as its characters, or null for one
    /// no declaration here says (#545). A blank around it is none of it. In
    /// <c>OPERATOR(pg_catalog.&amp;&amp;)</c> the schema is the one the server looks in first
    /// unasked, so the operator is the one without it; one of another schema is another operator
    /// wherever the search path does not find it.
    /// </summary>
    internal static string? OperatorOf(string text)
    {
        var token = text.Trim();
        if (Qualified().Match(token) is { Success: true } qualified)
        {
            if (qualified.Groups["schema"] is { Success: true, Value: var schema } && schema != "\"pg_catalog\"" && !schema.Equals("pg_catalog", StringComparison.OrdinalIgnoreCase))
                return null;

            token = qualified.Groups["operator"].Value;
        }

        return OperatorCharacters().IsMatch(token) && !token.Contains("--", StringComparison.Ordinal) && !token.Contains("/*", StringComparison.Ordinal) ? token : null;
    }

    [GeneratedRegex("""\AOPERATOR\s*\(\s*(?:(?<schema>"(?:[^"]|"")+"|[A-Za-z_][A-Za-z0-9_$]*)\s*\.\s*)?(?<operator>[^\s()]+)\s*\)\z""", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex Qualified();

    // PostgreSQL's operator characters, which the dialect holds an operator to as well.
    [GeneratedRegex(@"\A[+\-*/<>=~!@#%^&|`?]{1,63}\z", RegexOptions.CultureInvariant)]
    private static partial Regex OperatorCharacters();

    // 5.x left a null out and never wrote one, so a null that is there was not written by it.
    private static string Text(string entity, JsonProperty property)
        => property.Value.ValueKind == JsonValueKind.String
            ? property.Value.GetString()!
            : throw new InvalidOperationException(PgStrings.LegacyExclusionUnreadable(entity, $"'{property.Name}' is not text"));

    private static bool Flag(string entity, JsonProperty property) => property.Value.ValueKind switch
    {
        JsonValueKind.True  => true,
        JsonValueKind.False => false,
        _                   => throw new InvalidOperationException(PgStrings.LegacyExclusionUnreadable(entity, $"'{property.Name}' is neither true nor false")),
    };
}
