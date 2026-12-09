using System.Globalization;
using System.Text.Json;
using CodoMetis.EFCore.SchemaKit.SqlServer.Internal;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata;

namespace CodoMetis.EFCore.SchemaKit.SqlServer.Legacy.Internal;

/// <summary>
/// Reads the indexes <c>EFCore.ComplexIndexes</c> 5.x stored on an entity type of a SQL Server
/// model: the annotation <c>CustomIndex:CompositeIndexes</c>, a JSON list written by
/// <c>HasComplexIndex</c> on an entity type and <c>HasComplexCompositeIndex</c>.
/// </summary>
/// <remarks>
/// <para>
/// The format is 5.x's and is finished: <c>paths</c>, or <c>parts</c> (each a <c>path</c>, with
/// <c>desc</c>), <c>unique</c>, <c>filter</c>, <c>name</c>, and <c>props</c> with SQL Server's
/// options. This file changes only when a 5.x snapshot is found that it reads wrongly.
/// </para>
/// <para>
/// The PostgreSQL package reads the same annotation into its own declaration, with a reader of
/// its own: what the two have in common is the parse of a finished format, and what each makes
/// of it is its provider's. The copy was chosen over a reader in the kernel's contract (#380).
/// </para>
/// </remarks>
internal sealed class ComplexIndexes5xIndexReader : LegacyDeclarationReader<SqlServerIndex>
{
    /// <summary>5.x's <c>ComplexIndexAnnotations.CompositeIndexes</c>.</summary>
    public const string AnnotationName = "CustomIndex:CompositeIndexes";

    public override string Annotation => AnnotationName;

    protected override IEnumerable<SqlServerIndex> Read(IReadOnlyEntityType entityType, string value)
    {
        // 5.x read an empty annotation as no indexes, and so it is here.
        if (value.Length == 0) return [];

        var entity = entityType.ShortName();

        JsonDocument document;
        try
        {
            document = JsonDocument.Parse(value);
        }
        catch (JsonException exception)
        {
            throw new InvalidOperationException(SqlServerStrings.LegacyIndexUnreadable(entity, exception.Message), exception);
        }

        using (document)
        {
            if (document.RootElement.ValueKind != JsonValueKind.Array)
                throw new InvalidOperationException(SqlServerStrings.LegacyIndexUnreadable(entity, "it is not a list"));

            return [.. document.RootElement.EnumerateArray().Select(index => ReadIndex(entityType, index))];
        }
    }

    private static SqlServerIndex ReadIndex(IReadOnlyEntityType entityType, JsonElement json)
    {
        var entity = entityType.ShortName();
        if (json.ValueKind != JsonValueKind.Object)
            throw new InvalidOperationException(SqlServerStrings.LegacyIndexUnreadable(entity, "an index is not an object"));

        List<ComplexIndexes5xIndexes.Part>? paths = null, parts = null;
        string? filter = null, name = null;
        var unique = false;
        Dictionary<string, object?> options = new(StringComparer.Ordinal);

        // Every property is one 5.x wrote, or the index is not read: a property passed over is a
        // part of the index that is in the database and not in what is compared.
        foreach (var property in json.EnumerateObject())
        {
            switch (property.Name)
            {
                case "paths" when property.Value.ValueKind == JsonValueKind.Array:
                    paths = [.. property.Value.EnumerateArray().Select(path => path.ValueKind == JsonValueKind.String
                        ? new ComplexIndexes5xIndexes.Part(path.GetString(), null, null, false, null)
                        : throw new InvalidOperationException(SqlServerStrings.LegacyIndexUnreadable(entity, "a path is not text")))];
                    break;
                case "parts" when property.Value.ValueKind == JsonValueKind.Array:
                    parts = [.. property.Value.EnumerateArray().Select(part => ReadPart(entity, part))];
                    break;
                case "unique" when property.Value.ValueKind is JsonValueKind.True or JsonValueKind.False:
                    unique = property.Value.GetBoolean();
                    break;
                case "filter" when property.Value.ValueKind == JsonValueKind.String:
                    filter = property.Value.GetString();
                    break;
                case "name" when property.Value.ValueKind == JsonValueKind.String:
                    name = property.Value.GetString();
                    break;
                case "props" when property.Value.ValueKind == JsonValueKind.Object:
                    foreach (var option in property.Value.EnumerateObject())
                        options[option.Name] = Value(entity, option);
                    break;
                default:
                    throw new InvalidOperationException(SqlServerStrings.LegacyIndexUnreadable(entity, $"an index holds '{property.Name}' in a form 5.x did not write"));
            }
        }

        // 5.x's own rule: parts, when they are there, are the index, and paths are not looked at.
        return ComplexIndexes5xIndexes.Build(entityType, parts ?? paths ?? [], unique, filter, name, options);
    }

    private static ComplexIndexes5xIndexes.Part ReadPart(string entity, JsonElement json)
    {
        if (json.ValueKind != JsonValueKind.Object)
            throw new InvalidOperationException(SqlServerStrings.LegacyIndexUnreadable(entity, "a part is not an object"));

        string? path = null, expression = null, template = null, nulls = null;
        var descending = false;
        foreach (var property in json.EnumerateObject())
        {
            switch (property.Name)
            {
                case "path" when property.Value.ValueKind == JsonValueKind.String:
                    path = property.Value.GetString();
                    break;
                case "expr" when property.Value.ValueKind == JsonValueKind.String:
                    expression = property.Value.GetString();
                    break;
                case "tmpl" when property.Value.ValueKind == JsonValueKind.String:
                    template = property.Value.GetString();
                    break;
                case "desc" when property.Value.ValueKind is JsonValueKind.True or JsonValueKind.False:
                    descending = property.Value.GetBoolean();
                    break;
                case "nulls" when property.Value.ValueKind == JsonValueKind.String:
                    nulls = property.Value.GetString();
                    break;
                default:
                    throw new InvalidOperationException(SqlServerStrings.LegacyIndexUnreadable(entity, $"a part holds '{property.Name}' in a form 5.x did not write"));
            }
        }

        return new ComplexIndexes5xIndexes.Part(path, expression, template, descending, nulls);
    }

    // As 5.x read its own options back: text and flags as they are, a number as a number, a list
    // as a list of texts with an empty text where an entry is null.
    private static object? Value(string entity, JsonProperty option) => option.Value.ValueKind switch
    {
        JsonValueKind.String => option.Value.GetString(),
        JsonValueKind.True   => true,
        JsonValueKind.False  => false,
        // Each as its own type: one conditional over both would make every number a double.
        JsonValueKind.Number => option.Value.TryGetInt64(out var whole) ? (object)whole : option.Value.GetDouble(),
        JsonValueKind.Array  => option.Value.EnumerateArray().Select(entry => entry.ValueKind == JsonValueKind.String ? entry.GetString()! : "").ToArray(),
        _                    => throw new InvalidOperationException(SqlServerStrings.LegacyIndexUnreadable(entity, $"the option '{option.Name}' is neither text, a flag, a number nor a list")),
    };
}

/// <summary>
/// Reads an index 5.x stored on a property of a SQL Server model: the marker
/// <c>CustomIndex:IsIndexed</c>, written by <c>HasComplexIndex</c> on a property of a complex
/// type, with the annotations beside it that describe the index.
/// </summary>
internal sealed class ComplexIndexes5xPropertyIndexReader : LegacyPropertyDeclarationReader<SqlServerIndex>
{
    /// <summary>5.x's <c>ComplexIndexAnnotations.IsIndexed</c>.</summary>
    public const string AnnotationName = "CustomIndex:IsIndexed";

    public override string Annotation => AnnotationName;

    protected override IEnumerable<SqlServerIndex> Read(IReadOnlyEntityType entityType, string path, IReadOnlyProperty property, object? value)
    {
        // 5.x read the marker with "is true": anything else declares nothing.
        if (value is not true) return [];

        // Beside the marker: whether it is unique, its condition and its name, and SQL Server's
        // options under their own names. 5.x carried those options to its index, and every
        // annotation of Npgsql's so as to refuse it; every other annotation of the property is a
        // fact about its column, and was passed over.
        Dictionary<string, object?> options = new(StringComparer.Ordinal);
        foreach (var annotation in property.GetAnnotations())
        {
            if (ComplexIndexes5xIndexes.IsOption(annotation.Name)) options[annotation.Name] = annotation.Value;
        }

        return
        [
            ComplexIndexes5xIndexes.Build(
                entityType,
                [new ComplexIndexes5xIndexes.Part(path, null, null, false, null)],
                property.FindAnnotation("CustomIndex:IsUnique")?.Value is true,
                property.FindAnnotation("CustomIndex:Filter")?.Value as string,
                property.FindAnnotation("CustomIndex:Name")?.Value as string,
                options),
        ];
    }
}

/// <summary>
/// One index as 5.x stored it for SQL Server, as the <see cref="SqlServerIndex" /> that declares
/// the same object.
/// </summary>
/// <remarks>
/// <para>
/// The index is resolved by the rules a declaration is resolved by, not by 5.x's. For what is read
/// here the two agree on the object: a path is its property's column, a filter's <c>{Path}</c>
/// likewise, and a default name is <c>IX_{table}_{columns}</c>. That is not argued, it is measured:
/// the fixture scaffolded by the published 5.6.0 diffs to nothing against the same model declared
/// here, and the script EF Core's generator wrote for 5.x's migration leaves the indexes
/// <c>EnsureCreated()</c> builds (<c>LegacyIndexHandoverTests</c>).
/// </para>
/// <para>
/// 5.x on SQL Server had no generator of its own: it scaffolded EF Core's <c>CreateIndex</c> with
/// SQL Server's annotations, which EF Core's generator writes. So no operation of a migration it
/// scaffolded needs to be replayed, and this package has no rewriter for one (measured on the
/// fixture, #380).
/// </para>
/// <para>
/// Where <see cref="SqlServerIndex" /> cannot say what 5.x stored, the index is refused by name.
/// It is in the database: left out, it would be created a second time by the next migration, and
/// never dropped by one that removes it from the model.
/// </para>
/// </remarks>
internal static class ComplexIndexes5xIndexes
{
    /// <summary>A part as 5.x stored it: a path, or SQL Server's refusal of anything else.</summary>
    public sealed record Part(string? Path, string? Expression, string? Template, bool Descending, string? Nulls);

    private const string RenderingVersionAnnotation = "CustomIndex:RenderingVersion";

    // SQL Server's index options as 5.x stored them: the names of EF Core's own annotations,
    // which its generator writes.
    private const string Clustered = "SqlServer:Clustered";
    private const string Include = "SqlServer:Include";
    private const string Online = "SqlServer:Online";
    private const string FillFactor = "SqlServer:FillFactor";
    private const string SortInTempDb = "SqlServer:SortInTempDb";
    private const string DataCompression = "SqlServer:DataCompression";

    /// <summary>
    /// Whether an annotation of a property is one 5.x carried from it to its index: SQL Server's
    /// six options, and every annotation of Npgsql's, which 5.x carried so as to refuse it.
    /// </summary>
    public static bool IsOption(string annotation)
        => annotation is Clustered or Include or Online or FillFactor or SortInTempDb or DataCompression
           || annotation.StartsWith("Npgsql:", StringComparison.Ordinal);

    // The third rendering version (5.5.0) gave every table of a TPC hierarchy its copy, and a
    // unique nonclustered index without a condition the filter IS NOT NULL over its keys that
    // can be null. A snapshot without the annotation is of the first.
    private const int CopiesAndNullFilters = 3;

    private static int RenderingVersion(IReadOnlyModel model) => model.FindAnnotation(RenderingVersionAnnotation)?.Value is int version ? version : 1;

    public static SqlServerIndex Build(
        IReadOnlyEntityType entityType,
        IReadOnlyList<Part> parts,
        bool unique,
        string? filter,
        string? name,
        IReadOnlyDictionary<string, object?> options)
    {
        var entity = entityType.ShortName();
        if (parts.Count == 0)
            throw new InvalidOperationException(SqlServerStrings.LegacyIndexUnreadable(entity, "an index has no parts"));

        var index = name ?? string.Join(", ", parts.Select(part => part.Path ?? part.Expression ?? part.Template));

        InvalidOperationException CannotSay(string what, string wayOff) => new(SqlServerStrings.LegacyIndexCannotSay(entity, index, what, wayOff));

        List<SqlServerKey> keys = [];
        foreach (var part in parts)
        {
            switch (part)
            {
                case { Path: { Length: > 0 } path, Expression: null, Template: null }:
                    if (part.Nulls is not null)
                        throw CannotSay($"puts the nulls of '{path}' {part.Nulls.ToLowerInvariant()}, and SQL Server has no order for nulls", "");
                    keys.Add(new SqlServerKey(path) { Descending = part.Descending });
                    break;
                case { Path: null, Expression: { Length: > 0 } sql, Template: null }:
                    throw CannotSay($"is on the expression '{sql}'", SqlServerStrings.ComputedColumnInstead);
                case { Path: null, Expression: null, Template: { Length: > 0 } template }:
                    throw CannotSay($"is on the expression '{template}'", SqlServerStrings.ComputedColumnInstead);
                default:
                    throw new InvalidOperationException(SqlServerStrings.LegacyIndexUnreadable(entity, "a part needs exactly one of 'path', 'expr' and 'tmpl'"));
            }
        }

        var version = RenderingVersion(entityType.Model);

        // Before its third rendering version 5.x had the index in the declaring type's table
        // alone. Read as a declaration it would say the derived types' tables hold copies.
        if (entityType.GetMappingStrategy() == RelationalAnnotationNames.TpcMappingStrategy
            && entityType.GetDirectlyDerivedTypes().Any()
            && version < CopiesAndNullFilters)
            throw CannotSay(
                "is on a type of a TPC hierarchy with derived types, in a snapshot scaffolded before 5.5.0, where the index is in that type's table alone",
                SqlServerStrings.MoveTo56First);

        foreach (var option in options.Keys)
        {
            if (!IsOption(option) || option.StartsWith("Npgsql:", StringComparison.Ordinal))
                throw CannotSay($"carries the option '{option}', which is none of SQL Server's that 5.x wrote for an index", "");
        }

        var clustered = Flag(entity, options, Clustered) ?? false;
        var online = Flag(entity, options, Online) ?? false;
        var sortInTempDb = Flag(entity, options, SortInTempDb) ?? false;

        int? fillFactor = options.TryGetValue(FillFactor, out var factor)
            ? factor switch
            {
                int number and >= 1 and <= 100                                                               => number,
                long number and >= 1 and <= 100                                                              => (int)number,
                string text when int.TryParse(text, NumberStyles.Integer, CultureInfo.InvariantCulture, out var number) && number is >= 1 and <= 100 => number,
                _ => throw CannotSay($"has the fill factor '{factor}', and SQL Server's is a whole number from 1 to 100", ""),
            }
            : null;

        var compression = options.TryGetValue(DataCompression, out var compressed)
            ? Compressed(compressed) ?? throw CannotSay($"has the data compression '{compressed}', and an index of SQL Server's is compressed by none, row or page", "")
            : null;

        var include = options.TryGetValue(Include, out var included)
            ? (included as IEnumerable<string?> ?? throw Unreadable(entity, Include)).Select(entry => IncludedPath(entityType, entry ?? "") ?? throw CannotSay(
                $"includes '{entry}', which is neither a property of {entity} nor the column of one", "")).ToArray()
            : [];

        var condition = filter is null ? null : SqlTemplate.Raw(filter);

        // A unique nonclustered index without a condition of its own: 5.x gave it the filter
        // IS NOT NULL over its keys whose columns can be null, from its third rendering version,
        // as EF Core does for its own unique indexes. It is in the database, so it is the index's.
        if (condition is null && unique && !clustered && version >= CopiesAndNullFilters)
            condition = NotNull(entityType, keys);

        SqlServerIndex declared;
        try
        {
            if (clustered)
            {
                // 5.x refused both at the diff; a snapshot that holds them is no database's.
                if (include.Length > 0) throw CannotSay("is clustered and includes columns, which a clustered index cannot", "");
                if (condition is not null) throw CannotSay("is clustered and has a condition, which a clustered index cannot", "");
                declared = new SqlServerIndex.Clustered([.. keys]);
            }
            else
            {
                declared = new SqlServerIndex.Nonclustered([.. keys])
                {
                    Include = [.. include],
                    Where = condition is null ? null : new Predicate(condition),
                };
            }
        }
        catch (ArgumentException refused)
        {
            throw CannotSay($"is refused as a declaration: {refused.Message}", "");
        }

        return declared with
        {
            // The epoch whose rules were measured against 5.x's, whatever a new declaration carries by then.
            Epoch = 1,
            Name = name,
            Unique = unique,
            FillFactor = fillFactor,
            Compression = compression,
            Online = online,
            SortInTempDb = sortInTempDb,
        };
    }

    private static InvalidOperationException Unreadable(string entity, string option)
        => new(SqlServerStrings.LegacyIndexUnreadable(entity, $"the option '{option}' is not of the type 5.x wrote"));

    private static bool? Flag(string entity, IReadOnlyDictionary<string, object?> options, string option)
        => options.TryGetValue(option, out var value) ? value as bool? ?? throw Unreadable(entity, option) : null;

    // As 5.x read the option back (its CoerceDataCompression): EF Core's enum on a property, a
    // number from the JSON list, or the case's name. EF Core's DataCompressionType has the three.
    private static Compression? Compressed(object? value)
    {
        var number = value switch
        {
            DataCompressionType stated => (long)stated,
            int whole  => whole,
            long whole => whole,
            string text => text.ToLowerInvariant() switch { "none" => 0, "row" => 1, "page" => 2, _ => -1 },
            _ => -1,
        };

        return number switch
        {
            0 => SqlServer.Compression.None,
            1 => SqlServer.Compression.Row,
            2 => SqlServer.Compression.Page,
            _ => null,
        };
    }

    /// <summary>
    /// 5.x's filter of a unique index, <c>[c] IS NOT NULL AND …</c> over its keys whose columns can
    /// be null in the table, in the order of the keys; null when none can.
    /// </summary>
    /// <remarks>
    /// Written as the package's own text around the keys' paths, and as the translator writes
    /// <c>x =&gt; x.A != null &amp;&amp; x.B != null</c>: each <c>&amp;&amp;</c> in parentheses,
    /// which 5.x did not write. The server keeps the two as one filter, and the model declares
    /// the index with that lambda (<c>LegacyIndexHandoverTests</c>).
    /// </remarks>
    private static SqlTemplate? NotNull(IReadOnlyEntityType entityType, IReadOnlyList<SqlServerKey> keys)
    {
        // The table the type's rows are in, or the first of a type derived from it under TPC: a
        // column can be null in every table the index is in, or in none.
        var table = StoreObjectIdentifier.Create(entityType, StoreObjectType.Table)
                    ?? entityType.GetDerivedTypes().Select(type => StoreObjectIdentifier.Create(type, StoreObjectType.Table)).FirstOrDefault(found => found is not null);
        if (table is not { } named) return null;

        var nullable = keys.Where(key => PropertyOf(entityType, key.Path) is { } property && property.IsColumnNullable(named)).ToList();
        return nullable.Count == 0
            ? null
            : SqlTemplate.FromPlaceholders(nullable.Skip(1).Aggregate(
                $"{{{nullable[0].Path}}} IS NOT NULL",
                (conjunction, key) => $"({conjunction} AND {{{key.Path}}} IS NOT NULL)"));
    }

    /// <summary>The property a path names, through complex properties; a step past it is a member of its value, which has the property's column.</summary>
    private static IReadOnlyProperty? PropertyOf(IReadOnlyEntityType entityType, string path)
    {
        IReadOnlyTypeBase current = entityType;
        foreach (var segment in path.Split('.'))
        {
            if (current.FindProperty(segment) is { } property) return property;
            if (current.FindComplexProperty(segment) is not { } complex) return null;
            current = complex.ComplexType;
        }

        return null;
    }

    /// <summary>
    /// An entry of 5.x's include list as a property path. 5.x took an entry for a path first and
    /// for a column's name otherwise, and a declaration takes paths alone.
    /// </summary>
    /// <remarks>
    /// The entry is only told from a column's name here. As a path it is handed on as it stands,
    /// and the resolver says which column it is, as it does for a key.
    /// </remarks>
    private static string? IncludedPath(IReadOnlyEntityType entityType, string entry)
    {
        if (entry.Length == 0) return null;
        if (Names(entityType, entry)) return entry;

        // The column as the property has it in the entity type's table: asked without the table,
        // a property of a complex type answers with its own name.
        var table = StoreObjectIdentifier.Create(entityType, StoreObjectType.Table);
        return Columns(entityType, prefix: "", table).Where(column => string.Equals(column.Column, entry, StringComparison.Ordinal)).Select(column => column.Path).FirstOrDefault();

        static bool Names(IReadOnlyEntityType entityType, string path)
        {
            var segments = path.Split('.');
            IReadOnlyTypeBase current = entityType;
            for (var i = 0; i < segments.Length - 1; i++)
            {
                if (current.FindComplexProperty(segments[i]) is { } complex)
                {
                    current = complex.ComplexType;
                    continue;
                }

                // One step past a property, to a member of its value object: 5.x resolved an
                // included entry by the walk it had for a key, so "Email.Value" was the column of
                // Email. A snapshot keeps such a property as one of the stored type, on a type
                // without a CLR type, and no converter, so nothing is left to hold the member
                // against: it is taken as it is, as the resolver takes it there and as 5.x did.
                return i == segments.Length - 2
                       && current.IsPropertyBag
                       && current.FindProperty(segments[i]) is { } property
                       && property.IsIndexerProperty();
            }

            return current.FindProperty(segments[^1]) is not null || current.FindComplexProperty(segments[^1]) is not null;
        }

        static IEnumerable<(string Path, string? Column)> Columns(IReadOnlyTypeBase type, string prefix, StoreObjectIdentifier? table)
        {
            foreach (var property in type.GetProperties())
                yield return (prefix + property.Name, table is { } named ? property.GetColumnName(named) : property.GetColumnName());

            foreach (var complex in type.GetComplexProperties())
            {
                if (complex.IsCollection || complex.ComplexType.GetContainerColumnName() is { }) yield return (prefix + complex.Name, complex.ComplexType.GetContainerColumnName());
                else foreach (var column in Columns(complex.ComplexType, $"{prefix}{complex.Name}.", table)) yield return column;
            }
        }
    }
}
