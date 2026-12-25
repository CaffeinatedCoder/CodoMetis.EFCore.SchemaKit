using System.Reflection;
using System.Text.RegularExpressions;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Metadata;
using Microsoft.EntityFrameworkCore.Migrations;

namespace CodoMetis.EFCore.SchemaKit.Tests.Harness;

/// <summary>A model that is refused, and the provider's options it is refused under.</summary>
internal sealed record RefusedModel(string Name, Action<ModelBuilder> Build, Action<DbContextOptionsBuilder<ModelOf>> Provider);

/// <summary>
/// One thing has one name and one format in the details of every finding (#653): the list in the
/// documentation of <see cref="SchemaDiagnostic" />, held to a real finding of each kind an assembly
/// has. The models are the rows of the package's tables of refusals and of ways out, each as it is
/// and once more in a default schema, where every table has one.
/// </summary>
internal static partial class FindingWords
{
    private const string Schema = "wording";

    /// <summary>
    /// Holds every finding of the package's that these models are refused with, and that there is
    /// one of each kind: a kind that is added needs a row, or it fails here.
    /// </summary>
    public static void Hold(Assembly package, IEnumerable<RefusedModel> models)
    {
        HashSet<Type> met = [];
        List<string> wrong = [];
        foreach (var model in models)
        {
            foreach (var schema in new[] { null, Schema })
            {
                using var context = Leaving.Context(model.Provider, builder =>
                {
                    if (schema is not null) builder.HasDefaultSchema(schema);
                    model.Build(builder);
                });

                foreach (var finding in Findings(context).Where(finding => finding.GetType().Assembly == package))
                {
                    if (schema is not null) met.Add(finding.GetType());
                    wrong.AddRange(Wrong(finding, Leaving.Own(context)).Select(what => $"{model.Name}{(schema is null ? "" : ", in a schema")}: {finding.Id} {what}"));
                }
            }
        }

        var kinds = package.GetTypes().Where(type => type.IsSubclassOf(typeof(SchemaDiagnostic)) && !type.IsAbstract);
        wrong.AddRange(kinds.Except(met).Select(kind => $"No model here is refused with a {kind.Name}: give it a row in the table of refusals."));
        Assert.IsEmpty(wrong, string.Join("\n", wrong));
    }

    /// <summary>The findings a context's own model is refused with; none where it is taken, or refused before it is looked at as a whole.</summary>
    public static IReadOnlyList<SchemaDiagnostic> Findings(DbContext context)
    {
        try
        {
            context.GetServiceOf<IMigrationsModelDiffer>().GetDifferences(null, Leaving.Own(context));
            return [];
        }
        catch (SchemaValidationException refused)
        {
            return refused.Diagnostics;
        }
        catch (Exception refused) when (refused is not AssertFailedException)
        {
            return [];
        }
    }

    private static IEnumerable<string> Wrong(SchemaDiagnostic finding, IRelationalModel model)
    {
        var details = finding.Details;
        var kernels = finding.GetType().Assembly == typeof(SchemaDiagnostic).Assembly;
        var names = details.Keys.ToList();

        if (!kernels && (names is not ["table", "object", .., "wayOut"]))
            yield return $"has {string.Join(" ", names)}: a package's kind has table and object first and wayOut last.";

        if (details.TryGetValue("object", out var declared))
        {
            var (error, type) = Declared(declared, model);
            if (error is not null) yield return error;
            if (!finding.Message.Contains(declared, StringComparison.Ordinal)) yield return $"does not name '{declared}' in its message: {finding.Message}";

            var tables = type is null ? [""] : TablesOf(type, model);
            if (!tables.Contains(details["table"], StringComparer.Ordinal))
                yield return $"says the table '{details["table"]}', and '{declared}' is on {string.Join(" or ", tables)}.";
            if (type is not null && !finding.Message.Contains($"'{details["table"]}'", StringComparison.Ordinal)) yield return $"does not name its table in its message: {finding.Message}";
        }

        foreach (var several in new[] { "usedBy", "neededBy", "objects" })
            if (details.TryGetValue(several, out var objects))
                foreach (var one in objects.Split("; "))
                    if (Declared(one, model).Error is { } error) yield return $"{several}: {error}";

        if (details.TryGetValue("tables", out var split) && split.Length > 0)
            foreach (var table in split.Split("; "))
                if (model.Tables.All(known => known.SchemaQualifiedName != table)) yield return $"names the table '{table}', and the model has {string.Join(", ", model.Tables.Select(known => known.SchemaQualifiedName))}.";

        var columns = model.Tables.SelectMany(table => table.Columns).ToList();
        var properties = model.Model.GetEntityTypes().SelectMany(Properties).ToList();

        if (details.TryGetValue("column", out var column) && columns.All(known => known.Name != column)
            && model.Model.GetEntityTypes().SelectMany(type => type.GetComplexProperties()).All(document => document.ComplexType.GetContainerColumnName() != column))
            yield return $"names '{column}' as a column, and the model has none of that name.";

        if (details.TryGetValue("property", out var path) && properties.All(known => known.Path != path))
            yield return $"names '{path}' as a property, and the model has none by that path.";

        if (details.TryGetValue("member", out var member) && properties.All(known => known.Json != member))
            yield return $"names '{member}' as a member of a document, and no document has one by these names.";

        if (details.TryGetValue("storeType", out var storeType)
            && columns.All(known => known.StoreType != storeType) && properties.All(known => known.StoreType != storeType))
            yield return $"says the type '{storeType}', and no column and no member is of it.";

        if (details.TryGetValue("reason", out var reason) && WaysOut.NamesOne(reason)) yield return $"says what to do in its reason: {reason}";

        foreach (var sentence in new[] { "reason", "wayOut" })
            if (details.TryGetValue(sentence, out var said) && !said.EndsWith('.')) yield return $"has a {sentence} that ends in no sentence: {said}";
    }

    // Pg.Index btree 's.ix' on Cust: an owner and a kind the entity type declares, or the model. A
    // default name is not said by the declaration, so a name is held to it where it states one.
    private static (string? Error, IEntityType? Type) Declared(string described, IRelationalModel model)
    {
        if (Description().Match(described) is not { Success: true } match) return ($"'{described}' is no description of a declared object, as Pg.Index btree 's.ix' on Cust is.", null);

        var on = match.Groups["type"].Value;
        List<IReadOnlyAnnotatable> places = on.Length == 0 ? [model.Model] : [.. model.Model.GetEntityTypes().Where(type => type.ShortName() == on)];
        var kind = $"\"$kind\":\"{match.Groups["kind"].Value}\"";
        var stated = $"\"name\":\"{match.Groups["name"].Value.Split('.')[^1]}\"";
        foreach (var place in places)
            foreach (var value in place.GetAnnotations().Where(annotation => annotation.Name.StartsWith($"CodoMetis:{match.Groups["owner"].Value}:", StringComparison.Ordinal)).Select(annotation => (string)annotation.Value!))
                if (value.Contains(kind, StringComparison.Ordinal) && (!value.Contains("\"name\":", StringComparison.Ordinal) || value.Contains(stated, StringComparison.Ordinal) || value.Contains('\\', StringComparison.Ordinal)))
                    return (null, place as IEntityType);

        return ($"'{described}' is nothing the model declares.", null);
    }

    private static IReadOnlyList<string> TablesOf(IEntityType type, IRelationalModel model)
        => [.. model.Tables.Where(table => table.EntityTypeMappings.Any(mapping => type.IsAssignableFrom((IReadOnlyEntityType)mapping.TypeBase))).Select(table => table.SchemaQualifiedName)];

    private static IEnumerable<(string Path, string Json, string? StoreType)> Properties(IReadOnlyTypeBase type)
        => type.GetProperties().Select(property => (property.Name, property.GetJsonPropertyName() ?? property.Name, property.FindTypeMapping() is Microsoft.EntityFrameworkCore.Storage.RelationalTypeMapping mapping ? mapping.StoreType : null))
            .Concat(type.GetComplexProperties().SelectMany(complex => Properties(complex.ComplexType).Select(inner => (
                $"{complex.Name}.{inner.Path}",
                complex.DeclaringType is IReadOnlyEntityType ? inner.Json : $"{complex.GetJsonPropertyName() ?? complex.Name}.{inner.Json}",
                inner.StoreType)).Prepend((complex.Name, complex.Name, complex.ComplexType.GetContainerColumnType()))));

    [GeneratedRegex(@"\A(?<owner>\S+) (?<kind>\S+) '(?<name>.+)' (?:on (?<type>.+)|of the model)\z", RegexOptions.Singleline)]
    private static partial Regex Description();
}
