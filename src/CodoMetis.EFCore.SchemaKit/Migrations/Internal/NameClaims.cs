using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata;

namespace CodoMetis.EFCore.SchemaKit.Migrations.Internal;

/// <summary>
/// The names a model's objects take, and the ones taken twice (design, section 9.8; #44).
/// </summary>
/// <remarks>
/// <para>
/// A name is taken in a namespace, and which one is the database's rule: a PostgreSQL index is a
/// relation of its schema, a constraint is named within its table, and an exclusion constraint
/// takes both, since its index is a relation. A contributor says it for its objects
/// (<c>Claims</c>), the dialect for EF Core's (<see cref="ISchemaDialect.Claims" />). 5.x compared
/// each kind with itself, and a constraint named like another kind's object replaced it or failed
/// at apply.
/// </para>
/// <para>
/// Whether two names in one namespace are one name is the database's rule too, and the dialect
/// says it (<see cref="ISchemaDialect.Compare" />, issue 396), for the names and for the schemas
/// and tables of their scopes: one name, two names, or not decided without the database. A pair
/// that is one name is a collision (<c>SK1001</c>); a pair that is not decided is refused as two
/// names that may be one (<c>SK1002</c>), since the migration would be refused by a database that
/// takes them for one.
/// </para>
/// <para>
/// Two of EF Core's own objects that collide are EF Core's to report, and are not reported here.
/// </para>
/// </remarks>
internal static class NameClaims
{
    /// <summary>A name taken, and by whom.</summary>
    /// <param name="Claim">The name, and the namespace it is taken in.</param>
    /// <param name="By">The party, as a message names it.</param>
    /// <param name="Party">The party itself: two claims of one party never collide with each other.</param>
    /// <param name="Ours">Whether the party is a declaration, not one of EF Core's own objects.</param>
    internal sealed record Taken(NameClaim Claim, string By, object Party, bool Ours);

    /// <summary>
    /// Every finding between the declared objects, and between one of them and one of EF Core's:
    /// a name taken twice, and two names the database may take for one.
    /// </summary>
    public static List<SchemaDiagnostic> Findings(
        IReadOnlyList<(ISchemaContributor Contributor, ISchemaDescriptor Descriptor, string Place, ISchemaObject Declaration)> declared,
        IRelationalModel model,
        ISchemaDialect dialect)
    {
        List<Taken> taken = [];
        foreach (var (contributor, descriptor, place, declaration) in declared)
            taken.AddRange(Of(contributor, descriptor, place, declaration, party: descriptor));

        var ours = taken.Count;
        taken.AddRange(OfTheModel(model, dialect));

        // Two objects that meet in two namespaces, as two exclusion constraints of one name do,
        // are one finding, and where they are one name in the one and may be one in the other,
        // the finding is the one that is certain. In the order the pairs are met in.
        var defaultSchema = DefaultSchemaOf(model, dialect);
        List<(object, object)> order = [];
        Dictionary<(object, object), (Taken First, Taken Second, NameComparison Said)> found = [];
        for (var i = 0; i < ours; i++)
        {
            for (var j = i + 1; j < taken.Count; j++)
            {
                var (first, second) = (taken[i], taken[j]);
                var said = Compare(first, second, defaultSchema, dialect);
                if (said == NameComparison.TwoNames) continue;

                var pair = (first.Party, second.Party);
                if (!found.TryGetValue(pair, out var before)) order.Add(pair);
                else if (before.Said == NameComparison.OneName || said != NameComparison.OneName) continue;

                found[pair] = (first, second, said);
            }
        }

        return [.. order.Select(pair => found[pair]).Select(SchemaDiagnostic (finding) => finding.Said == NameComparison.OneName
            ? new SchemaDiagnostic.NameCollision(finding.First.Claim.Name.Name, dialect.Describe(finding.First.Claim), finding.First.By, finding.Second.By)
            : new SchemaDiagnostic.PossibleNameCollision(
                finding.First.Claim.Name.Name, dialect.Describe(finding.First.Claim), finding.First.By,
                finding.Second.Claim.Name.Name, dialect.Describe(finding.Second.Claim), finding.Second.By))];
    }

    /// <summary>What a declared object takes, as its contributor says.</summary>
    /// <param name="contributor">The object's contributor, which says what it claims.</param>
    /// <param name="descriptor">The object.</param>
    /// <param name="place">Where it is declared, for the message: <c>on Thing</c>, or <c>of the model</c>.</param>
    /// <param name="declaration">Its declaration, for the message.</param>
    /// <param name="party">What stands for the object: claims of one party do not collide with each other.</param>
    public static IEnumerable<Taken> Of(ISchemaContributor contributor, ISchemaDescriptor descriptor, string place, ISchemaObject declaration, object party)
    {
        var by = Describe(declaration, descriptor, place);
        return contributor.Claims(descriptor).Distinct().Select(claim => new Taken(claim, by, party, Ours: true));
    }

    /// <summary>What a finding calls a declared object: its owner, its kind, its name and where it is declared.</summary>
    public static string Describe(ISchemaObject declaration, ISchemaDescriptor descriptor, string place)
        => $"{declaration.Owner} {declaration.Kind} '{descriptor.Name}' {place}";

    /// <summary>
    /// Whether two parties' claims may be one name in one namespace: the dialect says they are, or
    /// does not decide it. What a rename in place asks (issue 99): a name that may be held is
    /// taken for held, and the change is a rebuild, which is right either way.
    /// </summary>
    /// <param name="first">One party's claim.</param>
    /// <param name="second">The other's.</param>
    /// <param name="defaultSchema">The schema of a claim that names none: <see cref="DefaultSchemaOf" />.</param>
    /// <param name="dialect">The dialect, which says whether two names are one.</param>
    public static bool MayCollide(Taken first, Taken second, Identifier? defaultSchema, ISchemaDialect dialect)
        => Compare(first, second, defaultSchema, dialect) != NameComparison.TwoNames;

    /// <summary>
    /// Whether two parties' claims are one name in one namespace, as the dialect compares names:
    /// the names themselves, and the schemas and tables the claims are scoped to. Two claims of
    /// one party, of two kinds or of two kinds of scope are two names whatever they are called.
    /// </summary>
    /// <param name="first">One party's claim.</param>
    /// <param name="second">The other's.</param>
    /// <param name="defaultSchema">The schema of a claim that names none: <see cref="DefaultSchemaOf" />.</param>
    /// <param name="dialect">The dialect, which says whether two names are one.</param>
    public static NameComparison Compare(Taken first, Taken second, Identifier? defaultSchema, ISchemaDialect dialect)
    {
        if (ReferenceEquals(first.Party, second.Party)) return NameComparison.TwoNames;

        // Two namespaces: an index of a table and a constraint of it may share a name where the database says so.
        if (!ReferenceEquals(first.Claim.Kind, second.Claim.Kind)) return NameComparison.TwoNames;

        var scopes = (first.Claim.Scope, second.Claim.Scope) switch
        {
            (SchemaScope.Table a, SchemaScope.Table b)   => Both(SameSchema(a.Ref.Schema, b.Ref.Schema), a.Ref.Name, b.Ref.Name),
            (SchemaScope.Schema a, SchemaScope.Schema b) => SameSchema(a.Name, b.Name),
            (SchemaScope.Database, SchemaScope.Database) => NameComparison.OneName,
            _                                            => NameComparison.TwoNames,
        };

        return Both(scopes, first.Claim.Name, second.Claim.Name);

        // What is two names in one part is two, and the names are not asked: most pairs end there.
        NameComparison Both(NameComparison before, Identifier a, Identifier b)
        {
            if (before == NameComparison.TwoNames) return NameComparison.TwoNames;

            var said = dialect.Compare(a, b);
            return said == NameComparison.OneName ? before : said;
        }

        // A table without a schema of its own is in the model's default schema, and the relational
        // model says so already. A model without one leaves the schema to the database, and the
        // dialect says which that is (#100): PostgreSQL's public. A dialect that does not know says
        // null, and then a table without a schema shares a namespace only with another without one.
        NameComparison SameSchema(Identifier? a, Identifier? b) => (a ?? defaultSchema, b ?? defaultSchema) switch
        {
            (null, null)           => NameComparison.OneName,
            (null, _) or (_, null) => NameComparison.TwoNames,
            var (one, other)       => dialect.Compare(one, other),
        };
    }

    /// <summary>
    /// The schema of an object that names none: the model's default schema, and failing that the
    /// dialect's, the schema the database puts it in. One answer for the claims and for the
    /// refusal of a create ahead of its schema (#318): the claims took the dialect's alone, so an
    /// object in no schema of a model with <c>HasDefaultSchema("app")</c> was in <c>app</c> to the one
    /// and in <c>public</c> to the other (#341, decided by the maintainer).
    /// </summary>
    public static Identifier? DefaultSchemaOf(IRelationalModel? model, ISchemaDialect dialect)
        => model?.Model.GetDefaultSchema() is { } schema ? new Identifier(schema) : dialect.DefaultSchema;

    /// <summary>What EF Core's own objects take, each asked of the dialect.</summary>
    public static IEnumerable<Taken> OfTheModel(IRelationalModel model, ISchemaDialect dialect)
    {
        foreach (var table in model.Tables)
        {
            var reference = new TableRef(table.Schema is null ? null : new Identifier(table.Schema), new Identifier(table.Name));

            foreach (var taken in Of(SchemaModelObject.Table, reference, table.Name, $"the table '{reference}'", table)) yield return taken;

            foreach (var index in table.Indexes)
                foreach (var taken in Of(SchemaModelObject.Index, reference, index.Name, $"the index '{index.Name}' on '{reference}'", index)) yield return taken;

            foreach (var constraint in table.UniqueConstraints)
            {
                var (kind, what) = constraint.GetIsPrimaryKey()
                    ? (SchemaModelObject.PrimaryKey, "primary key")
                    : (SchemaModelObject.UniqueConstraint, "unique constraint");
                foreach (var taken in Of(kind, reference, constraint.Name, $"the {what} '{constraint.Name}' of '{reference}'", constraint)) yield return taken;
            }

            foreach (var foreignKey in table.ForeignKeyConstraints)
                foreach (var taken in Of(SchemaModelObject.ForeignKey, reference, foreignKey.Name, $"the foreign key '{foreignKey.Name}' of '{reference}'", foreignKey)) yield return taken;

            foreach (var check in table.CheckConstraints)
            {
                if (check.Name is not { } name) continue;
                foreach (var taken in Of(SchemaModelObject.CheckConstraint, reference, name, $"the check constraint '{name}' of '{reference}'", check)) yield return taken;
            }
        }

        foreach (var sequence in model.Sequences)
        {
            var reference = new TableRef(sequence.Schema is null ? null : new Identifier(sequence.Schema), new Identifier(sequence.Name));
            foreach (var taken in Of(SchemaModelObject.Sequence, reference, sequence.Name, $"the sequence '{reference}'", sequence)) yield return taken;
        }

        // The names are EF Core's and are in the model already: they are compared, not written, so
        // they are taken as they are and not measured against the identifier limit.
        IEnumerable<Taken> Of(SchemaModelObject kind, TableRef table, string name, string by, object party)
            => dialect.Claims(kind, table, new Identifier(name)).Select(claim => new Taken(claim, by, party, Ours: false));
    }
}
