using System.Globalization;
using System.Text;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata;

namespace CodoMetis.EFCore.SchemaKit.Migrations.Internal;

/// <summary>
/// The names 5.x gave the copies of an object it declared on a TPC type, where the name was longer
/// than the database keeps (#545): cut and marked <c>~</c>, then <c>~1</c>, <c>~2</c>, as EF Core
/// shortens its own. A declaration here is refused for such a name, and says a shorter one; the
/// database a project comes with has the shortened one, and a drop of the name in full would not
/// find it.
/// </summary>
/// <remarks>
/// 5.x's own rule, from its differ (<c>ShortenIndexCopyNames</c>, <c>ShortenConstraintCopyNames</c>
/// and <c>ShortenIdentifier</c> of 5.6.0), which is finished: a pass over all copies of one kind,
/// in the order of their schemas, tables and names, and a shortened name that EF Core's own
/// indexes and constraints or another object of the kind has is not taken. A name that is stated
/// stays as it is in the declaring type's own table, whatever its length: 5.x refused it there.
/// </remarks>
internal static class LegacyCopyNames
{
    /// <param name="copies">The objects of 5.x's declarations that landed in more than one table, or in one that is not the declaring type's own.</param>
    /// <param name="objects">Every object of the model; a shortened copy takes its place there.</param>
    /// <param name="model">The model, which says the limit 5.x held its names to.</param>
    /// <param name="dialect">Counts a name as the database does, and says what names what.</param>
    public static void Shorten(List<DeclaredObject> copies, List<DeclaredObject> objects, IRelationalModel model, ISchemaDialect dialect)
    {
        if (model.Model.GetMaxIdentifierLength() is not (> 0 and var limit)) return;

        foreach (var kind in copies.GroupBy(copy => copy.Contributor))
        {
            List<DeclaredObject> longOnes = [.. kind.Where(copy => (copy.Suffixed || copy.Declaration.Name is null) && Length(copy.Descriptor.Name.Name.Name) > limit)];
            if (longOnes.Count == 0) continue;

            List<NameClaim> taken = [.. EFCores(model, dialect), .. objects.Where(item => ReferenceEquals(item.Contributor, kind.Key) && !longOnes.Contains(item, ReferenceEqualityComparer.Instance)).SelectMany(Claims)];
            foreach (var copy in longOnes
                         .OrderBy(copy => copy.Table!.Value.Schema, StringComparer.Ordinal)
                         .ThenBy(copy => copy.Table!.Value.Name, StringComparer.Ordinal)
                         .ThenBy(copy => copy.Descriptor.Name.Name.Name, StringComparer.Ordinal))
            {
                var full = copy.Descriptor.Name.Name.Name;
                var named = Named(copy, Cut(full, null));
                for (var uniquifier = 1; Claims(named).Any(claim => taken.Any(other => Same(claim, other))); uniquifier++)
                    named = Named(copy, Cut(full, uniquifier));

                taken.AddRange(Claims(named));
                objects[objects.FindIndex(item => ReferenceEquals(item, copy))] = named;
            }
        }

        int Length(string name) => dialect is SchemaDialect measured ? measured.LengthOf(name) : name.Length;

        string Cut(string name, int? uniquifier)
        {
            var suffix = uniquifier?.ToString(CultureInfo.InvariantCulture) ?? "";
            StringBuilder prefix = new();
            foreach (var rune in name.EnumerateRunes())
            {
                if (Length($"{prefix}{rune}~{suffix}") > limit) break;
                prefix.Append(rune.ToString());
            }

            return $"{prefix}~{suffix}";
        }

        static DeclaredObject Named(DeclaredObject copy, string name)
        {
            var named = copy with { Shortened = new Identifier(name) };
            var descriptor = named.UnderItsName(copy.Descriptor);
            return named with { Descriptor = descriptor, Before = descriptor };
        }

        static IEnumerable<NameClaim> Claims(DeclaredObject item) => item.Contributor.Claims(item.Descriptor);

        bool Same(NameClaim first, NameClaim second)
            => ReferenceEquals(first.Kind, second.Kind) && first.Scope.Equals(second.Scope) && dialect.Compare(first.Name, second.Name) is not NameComparison.TwoNames;
    }

    // What 5.x looked at of EF Core's: indexes, keys, foreign keys and check constraints, and no table.
    private static IEnumerable<NameClaim> EFCores(IRelationalModel model, ISchemaDialect dialect)
    {
        foreach (var table in model.Tables)
        {
            TableRef reference = new(table.Schema is null ? null : new Identifier(table.Schema), new Identifier(table.Name));
            IEnumerable<(SchemaModelObject Kind, string? Name)> names =
            [
                .. table.Indexes.Select(index => (SchemaModelObject.Index, (string?)index.Name)),
                .. table.UniqueConstraints.Select(key => (key.GetIsPrimaryKey() ? SchemaModelObject.PrimaryKey : SchemaModelObject.UniqueConstraint, (string?)key.Name)),
                .. table.ForeignKeyConstraints.Select(key => (SchemaModelObject.ForeignKey, (string?)key.Name)),
                .. table.CheckConstraints.Select(check => (SchemaModelObject.CheckConstraint, check.Name)),
            ];
            foreach (var (kind, name) in names)
                if (name is not null)
                    foreach (var claim in dialect.Claims(kind, reference, new Identifier(name)))
                        yield return claim;
        }
    }
}
