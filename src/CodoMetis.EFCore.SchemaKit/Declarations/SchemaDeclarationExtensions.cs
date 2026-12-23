using System.Diagnostics.CodeAnalysis;
using CodoMetis.EFCore.SchemaKit.Declarations.Internal;
using CodoMetis.EFCore.SchemaKit.Infrastructure.Internal;
using CodoMetis.EFCore.SchemaKit.Metadata.Internal;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Metadata;

namespace CodoMetis.EFCore.SchemaKit;

/// <summary>
/// Declaring, reading and amending schema objects on EF Core's own metadata. A provider's typed
/// entry point, a convention and a contributor's package all go through these.
/// </summary>
/// <remarks>
/// Reading and amending are a consumer's: a convention reads what is declared and changes it, and
/// needs no opt-in for that. <c>Declare</c> alone is marked experimental, on an entity type and
/// on the model: a consumer declares through a provider's typed entry point, and only a
/// contributor's package calls it.
/// <para>
/// An object of a table is declared on its entity type. An object of a schema or of the database,
/// an <see cref="IModelSchemaObject" />, is declared on the model, and has the same four methods
/// there.
/// </para>
/// </remarks>
public static class SchemaDeclarationExtensions
{
    /// <summary>
    /// Stores each declaration as its own annotation on the entity type. All of them, or none: a
    /// declaration whose key is taken, by one already on the entity type or by another in the same
    /// call, is refused before anything is stored.
    /// </summary>
    /// <remarks>
    /// A declaration never replaces another. Two declarations with the same explicit name, or two
    /// without a name that say the same, are one mistake and not an update:
    /// <see cref="Redeclare{TDeclaration}(IMutableEntityType, Func{TDeclaration, TDeclaration})" /> is how a declaration is changed.
    /// </remarks>
    /// <param name="entityType">The entity type the objects belong to.</param>
    /// <param name="declarations">The declarations.</param>
    /// <exception cref="InvalidOperationException">
    /// <c>UseSchemaKit()</c> is not on the context's options, they register no contributor for a
    /// declaration's owner, the owner's contributor is one of the model's
    /// (<see cref="ModelSchemaContributor{TDeclaration, TDescriptor}" />), or a declaration's key
    /// is taken.
    /// </exception>
    [Experimental(SchemaKitDiagnosticIds.ContributorContract)]
    public static void Declare(this IMutableEntityType entityType, IEnumerable<ISchemaObject> declarations)
    {
        ArgumentNullException.ThrowIfNull(entityType);
        ArgumentNullException.ThrowIfNull(declarations);
        Declare(Home.Of(entityType), declarations);
    }

    /// <summary>
    /// Stores each declaration as its own annotation on the model: an object of a schema or of the
    /// database, which belongs to no table. All of them, or none, by the rules of
    /// <see cref="Declare(IMutableEntityType, IEnumerable{ISchemaObject})" />.
    /// </summary>
    /// <remarks>
    /// Two declarations of one kind and one name are two when their schemas differ, or their
    /// signatures (<see cref="IModelSchemaObject" />). A declaration that holds a lambda is
    /// refused: a lambda becomes SQL from an entity type's columns, and the model has none. So is
    /// one whose SQL names a column by a property path, a <c>{Path}</c> or a column segment: a
    /// path is resolved in a table, and a declaration of the model is on none. SQL written by
    /// hand and a package's own text are taken as they are.
    /// <para>
    /// The annotation's name, <c>CodoMetis:{Owner}:{hash}</c>, is a declaration's and no other's
    /// on the model, as on an entity type: an annotation of the model of that form which this
    /// method did not write is read as a declaration all the same, and refuses every migration
    /// of the model.
    /// </para>
    /// </remarks>
    /// <param name="model">The model the objects belong to.</param>
    /// <param name="declarations">The declarations.</param>
    /// <exception cref="InvalidOperationException">
    /// <c>UseSchemaKit()</c> is not on the context's options, they register no contributor for a
    /// declaration's owner, the owner's contributor is one of a table's
    /// (<see cref="SchemaContributor{TDeclaration, TDescriptor}" />), a declaration's key is
    /// taken, or a declaration holds a lambda or names a column by a property path.
    /// </exception>
    [Experimental(SchemaKitDiagnosticIds.ContributorContract)]
    public static void Declare(this IMutableModel model, IEnumerable<IModelSchemaObject> declarations)
    {
        ArgumentNullException.ThrowIfNull(model);
        ArgumentNullException.ThrowIfNull(declarations);
        Declare(Home.Of(model), declarations);
    }

    private static void Declare(Home home, IEnumerable<ISchemaObject> declarations)
    {
        var target = (IMutableAnnotatable)home.Annotatable;
        SchemaKitModelStamp.Require(home.Model, home.Unquoted);

        // A declaration that holds a lambda is not SQL until the model is finalized, so it is held
        // as it is until then (issue 114). With a name its key is known now and is checked as any
        // other; without one its key is its content, and here it is compared as it was written.
        Dictionary<string, (ISchemaObject Declaration, object Value)> added = new(StringComparer.Ordinal);
        List<ISchemaObject> unbound = [];
        foreach (var declaration in declarations)
        {
            ArgumentNullException.ThrowIfNull(declaration, nameof(declarations));
            SchemaKitModelStamp.Require(home.Model, home.Unquoted, declaration.Owner, declaration.GetType());

            // An object of a schema, stored on an entity type: its key would be without its
            // schema, and it would be created once for each table the type is mapped to.
            if (!home.IsModel && declaration is IModelSchemaObject)
                throw new InvalidOperationException(SchemaKitStrings.DeclaredOnAnEntityType(
                    home.Unquoted, DeclarationCodec.Describe(declaration), declaration.GetType()));

            // Where the owner's contributor resolves (#444). The declaration's type says where it
            // belongs to the store, and the contributor's base class says where it can be
            // resolved; they are two types, which may share an owner and disagree.
            SchemaKitModelStamp.Require(home.Model, home.Unquoted, declaration.Owner, declaration.GetType(), home.IsModel);

            var isUnbound = DeclarationCodec.IsUnbound(declaration);

            // Nothing binds a lambda without an entity type, so one held here would never be stored.
            if (isUnbound && home.IsModel)
                throw new InvalidOperationException(SchemaKitStrings.LambdaOnTheModel(DeclarationCodec.Describe(declaration)));

            // Nor once the model's lambdas are bound: a convention that runs behind SchemaKit's (#600).
            if (isUnbound && SchemaKitBindingConvention.HasBound(home.Model))
                throw new InvalidOperationException(SchemaKitStrings.DeclaredAfterBinding(home.Within, DeclarationCodec.Describe(declaration)));

            // A column segment is a property path, resolved in the table a declaration lands on.
            // A declaration of the model lands on none, so the path would name nothing.
            if (home.IsModel && DeclarationCodec.ColumnOf(declaration) is { } path)
                throw new InvalidOperationException(SchemaKitStrings.ColumnOnTheModel(DeclarationCodec.Describe(declaration), path));

            if (isUnbound && declaration.Name is null)
            {
                if (unbound.Find(declaration.Equals) is { } earlierUnbound)
                    throw new InvalidOperationException(SchemaKitStrings.DeclaredTwice(
                        home.First, DeclarationCodec.Describe(earlierUnbound), DeclarationCodec.Describe(declaration)));
                if (UnboundDeclarations.Of(target, declaration.Owner).Any(held => held.Declaration.Equals(declaration)))
                    throw new InvalidOperationException(SchemaKitStrings.AlreadyDeclared(
                        home.First, DeclarationCodec.Describe(declaration)));

                unbound.Add(declaration);
                continue;
            }

            var key = DeclarationCodec.Key(declaration);

            if (added.TryGetValue(key, out var earlier))
                throw new InvalidOperationException(SchemaKitStrings.DeclaredTwice(
                    home.First, DeclarationCodec.Describe(earlier.Declaration), DeclarationCodec.Describe(declaration)));
            if (target.FindAnnotation(key) is not null)
                throw new InvalidOperationException(SchemaKitStrings.AlreadyDeclared(
                    home.First, DeclarationCodec.Describe(declaration)));

            added.Add(key, (declaration, isUnbound ? declaration : DeclarationCodec.Value(declaration)));
        }

        foreach (var (key, (_, value)) in added)
            target.SetAnnotation(key, value);
        foreach (var declaration in unbound)
            target.SetAnnotation(UnboundDeclarations.NextKey(target, declaration.Owner), declaration);
    }

    /// <summary>
    /// Replaces each declaration of one union on the entity type with <paramref name="amend" />'s
    /// answer for it: the one way a stored declaration changes. Every resulting key is computed
    /// first, and two declarations that would end up under one are refused before anything changes.
    /// </summary>
    /// <param name="entityType">The entity type.</param>
    /// <param name="amend">Returns the declaration to keep in place of the one it is given; the same value to leave it.</param>
    /// <typeparam name="TDeclaration">The contributor's declaration union.</typeparam>
    /// <returns>How many declarations changed.</returns>
    public static int Redeclare<TDeclaration>(this IMutableEntityType entityType, Func<TDeclaration, TDeclaration> amend)
        where TDeclaration : class, ISchemaDeclaration<TDeclaration>
    {
        ArgumentNullException.ThrowIfNull(entityType);
        ArgumentNullException.ThrowIfNull(amend);
        return Redeclare(Home.Of(entityType), amend);
    }

    /// <summary>
    /// Replaces each declaration of one union on the model with <paramref name="amend" />'s answer
    /// for it, by the rules of <see cref="Redeclare{TDeclaration}(IMutableEntityType, Func{TDeclaration, TDeclaration})" />.
    /// </summary>
    /// <param name="model">The model.</param>
    /// <param name="amend">Returns the declaration to keep in place of the one it is given; the same value to leave it.</param>
    /// <typeparam name="TDeclaration">The contributor's declaration union, of the model's.</typeparam>
    /// <returns>How many declarations changed.</returns>
    public static int Redeclare<TDeclaration>(this IMutableModel model, Func<TDeclaration, TDeclaration> amend)
        where TDeclaration : class, ISchemaDeclaration<TDeclaration>, IModelSchemaObject
    {
        ArgumentNullException.ThrowIfNull(model);
        ArgumentNullException.ThrowIfNull(amend);
        return Redeclare(Home.Of(model), amend);
    }

    private static int Redeclare<TDeclaration>(Home home, Func<TDeclaration, TDeclaration> amend)
        where TDeclaration : class, ISchemaDeclaration<TDeclaration>
    {
        var target = (IMutableAnnotatable)home.Annotatable;
        SchemaKitModelStamp.Require(home.Model, home.Unquoted, TDeclaration.OwnerId, typeof(TDeclaration));

        var current = Stored<TDeclaration>(target).ToList();

        // What each declaration becomes, and under which key: its own for one that is SQL or has a
        // name, and for one that is neither the place it was written at, so that it keeps its turn.
        List<(string? Key, object Value, TDeclaration Declaration, string? Was)> result = [];
        foreach (var (was, stored, declaration) in current)
        {
            var amended = amend(declaration) ?? throw new InvalidOperationException(SchemaKitStrings.AmendReturnedNull(home.Within));
            var isUnbound = DeclarationCodec.IsUnbound(amended);

            // Behind the binding a lambda added here would stay one, and a declaration that was
            // bound is held to what its lambda says (#600). One that never had one is SQL and may change.
            if (SchemaKitBindingConvention.HasBound(home.Model)
                && (isUnbound || SchemaKitBindingConvention.HasBound(home.Model, home.Annotatable, was)
                    && !(DeclarationCodec.Key(amended) == was && DeclarationCodec.Value(amended).Equals(stored))))
                throw new InvalidOperationException(SchemaKitStrings.RedeclaredAfterBinding(home.Within, DeclarationCodec.Describe(declaration)));

            if (isUnbound && home.IsModel)
                throw new InvalidOperationException(SchemaKitStrings.LambdaOnTheModel(DeclarationCodec.Describe(amended)));
            if (home.IsModel && DeclarationCodec.ColumnOf(amended) is { } path)
                throw new InvalidOperationException(SchemaKitStrings.ColumnOnTheModel(DeclarationCodec.Describe(amended), path));

            var key = isUnbound && amended.Name is null ? null : DeclarationCodec.Key(amended);

            var earlier = result.Find(r => key is null ? r.Key is null && r.Declaration.Equals(amended) : r.Key == key);
            if (earlier.Declaration is not null)
                throw new InvalidOperationException(SchemaKitStrings.RedeclaredOntoOneKey(
                    home.Within, DeclarationCodec.Describe(earlier.Declaration), DeclarationCodec.Describe(amended)));

            result.Add((key, isUnbound ? amended : DeclarationCodec.Value(amended), amended, was));
        }

        var kept = result
            .Select(r => r.Key ?? (UnboundDeclarations.IsHeldKey(r.Was!) ? r.Was! : null))
            .ToList();
        var changed = current.Count(c =>
        {
            var index = kept.IndexOf(c.Key);
            return index < 0 || !result[index].Value.Equals(c.Value);
        });

        foreach (var (key, _, _) in current)
            target.RemoveAnnotation(key);
        for (var i = 0; i < result.Count; i++)
        {
            if (kept[i] is { } key) target.SetAnnotation(key, result[i].Value);
        }
        for (var i = 0; i < result.Count; i++)
        {
            if (kept[i] is null) target.SetAnnotation(UnboundDeclarations.NextKey(target, TDeclaration.OwnerId), result[i].Value);
        }

        return changed;
    }

    /// <summary>
    /// The declarations of one union on the entity type, as the values they were declared as, in
    /// the order of their keys. The differ reads the same.
    /// </summary>
    /// <param name="entityType">The entity type.</param>
    /// <typeparam name="TDeclaration">The contributor's declaration union.</typeparam>
    public static IReadOnlyList<TDeclaration> GetDeclarations<TDeclaration>(this IReadOnlyEntityType entityType)
        where TDeclaration : class, ISchemaDeclaration<TDeclaration>
    {
        ArgumentNullException.ThrowIfNull(entityType);
        return [.. Stored<TDeclaration>(entityType).Select(s => s.Declaration)];
    }

    /// <summary>The declaration of one union with this explicit name, or null.</summary>
    /// <param name="entityType">The entity type.</param>
    /// <param name="name">The explicit name, as it was written: it is compared code point by code point, as a declaration's key is made.</param>
    /// <typeparam name="TDeclaration">The contributor's declaration union.</typeparam>
    /// <exception cref="InvalidOperationException">More than one declaration has the name, which two cases of a union may.</exception>
    public static TDeclaration? FindDeclaration<TDeclaration>(this IReadOnlyEntityType entityType, string name)
        where TDeclaration : class, ISchemaDeclaration<TDeclaration>
    {
        ArgumentNullException.ThrowIfNull(entityType);
        ArgumentException.ThrowIfNullOrEmpty(name);

        var found = entityType.GetDeclarations<TDeclaration>()
            .Where(d => string.Equals(d.Name, name, StringComparison.Ordinal))
            .ToList();

        return found.Count switch
        {
            0 => null,
            1 => found[0],
            _ => throw new InvalidOperationException(SchemaKitStrings.NameIsAmbiguous(Home.Of(entityType).First, TDeclaration.OwnerId, name)),
        };
    }

    /// <summary>
    /// The declarations of one union on the model, as the values they were declared as, in the
    /// order of their keys.
    /// </summary>
    /// <param name="model">The model.</param>
    /// <typeparam name="TDeclaration">The contributor's declaration union, of the model's.</typeparam>
    public static IReadOnlyList<TDeclaration> GetDeclarations<TDeclaration>(this IReadOnlyModel model)
        where TDeclaration : class, ISchemaDeclaration<TDeclaration>, IModelSchemaObject
    {
        ArgumentNullException.ThrowIfNull(model);
        return [.. Stored<TDeclaration>(model).Select(s => s.Declaration)];
    }

    /// <summary>The declaration of one union on the model with this schema and this explicit name, or null.</summary>
    /// <remarks>
    /// It finds by the schema as written, as the store keeps it: <c>FindDeclaration(null, "touch")</c>
    /// does not find a declaration written with the schema <c>public</c>, though on PostgreSQL the
    /// two are one object. Which schema a declaration that names none is in is said at the diff,
    /// where a model that declares both is refused as one object declared twice (#445).
    /// </remarks>
    /// <param name="model">The model.</param>
    /// <param name="schema">The schema as it was written, or null for a declaration that states none. Compared code point by code point, as a declaration's key is made.</param>
    /// <param name="name">The explicit name, as it was written, compared the same way.</param>
    /// <typeparam name="TDeclaration">The contributor's declaration union, of the model's.</typeparam>
    /// <exception cref="InvalidOperationException">
    /// More than one declaration has the schema and the name, which two cases of a union and two
    /// signatures may. <c>GetDeclarations</c> has them all, and a kind and a signature together name one.
    /// </exception>
    public static TDeclaration? FindDeclaration<TDeclaration>(this IReadOnlyModel model, string? schema, string name)
        where TDeclaration : class, ISchemaDeclaration<TDeclaration>, IModelSchemaObject
    {
        ArgumentNullException.ThrowIfNull(model);
        ArgumentException.ThrowIfNullOrEmpty(name);

        var found = model.GetDeclarations<TDeclaration>()
            .Where(d => string.Equals(d.Name, name, StringComparison.Ordinal) && string.Equals(d.Schema, schema, StringComparison.Ordinal))
            .ToList();

        return found.Count switch
        {
            0 => null,
            1 => found[0],
            _ => throw new InvalidOperationException(SchemaKitStrings.ModelNameIsAmbiguous(
                TDeclaration.OwnerId, schema is null ? name : $"{schema}.{name}")),
        };
    }

    // In the order of their keys, and a declaration that is held for binding after those, in the
    // order written.
    private static IEnumerable<(string Key, object Value, TDeclaration Declaration)> Stored<TDeclaration>(IReadOnlyAnnotatable declaring)
        where TDeclaration : class, ISchemaDeclaration<TDeclaration>
    {
        var prefix = DeclarationCodec.KeyPrefix(TDeclaration.OwnerId);
        return declaring.GetAnnotations()
            .Where(a => a.Name.StartsWith(prefix, StringComparison.Ordinal))
            .OrderBy(a => a.Name, StringComparer.Ordinal)
            .Select(a => a.Value switch
            {
                string value             => (a.Name, (object)value, DeclarationCodec.Read<TDeclaration>(a.Name, value)),
                TDeclaration declaration => (a.Name, declaration, declaration),
                _                        => throw new InvalidOperationException(SchemaKitStrings.DeclarationNotJson(a.Name)),
            });
    }

    /// <summary>
    /// Where declarations are stored: an entity type, or the model. The store's rules are the
    /// same for both; what differs is what a message calls the place.
    /// </summary>
    /// <param name="Annotatable">The entity type or the model.</param>
    /// <param name="Model">The model, which carries the stamp.</param>
    /// <param name="IsModel">Whether the declarations are the model's own.</param>
    /// <param name="Unquoted">The place where a message begins with it unquoted: an entity type's display name, or "The model".</param>
    /// <param name="First">The place at the beginning of a sentence.</param>
    /// <param name="Within">The place inside a sentence.</param>
    private readonly record struct Home(IReadOnlyAnnotatable Annotatable, IReadOnlyModel Model, bool IsModel, string Unquoted, string First, string Within)
    {
        public static Home Of(IReadOnlyEntityType entityType)
            => new(entityType, entityType.Model, IsModel: false, entityType.DisplayName(), $"'{entityType.DisplayName()}'", $"'{entityType.DisplayName()}'");

        public static Home Of(IReadOnlyModel model)
            => new(model, model, IsModel: true, "The model", "The model", "the model");
    }
}

/// <summary>
/// The declarations an entity type holds as they were written, until its model is finalized: each
/// has a lambda that is not SQL yet. One with a name is under the key it will keep. One without is
/// under a key no stored declaration can have, numbered in the order it was written.
/// </summary>
internal static class UnboundDeclarations
{
    // A stored key ends in sixteen hexadecimal digits.
    private const char Held = '~';

    public static bool IsHeldKey(string key) => key.LastIndexOf(':') is var colon and >= 0 && colon + 1 < key.Length && key[colon + 1] == Held;

    public static string NextKey(IReadOnlyAnnotatable declaring, string owner)
    {
        var prefix = DeclarationCodec.KeyPrefix(owner) + Held;
        var next = declaring.GetAnnotations()
            .Where(a => a.Name.StartsWith(prefix, StringComparison.Ordinal))
            .Select(a => int.Parse(a.Name.AsSpan(prefix.Length), System.Globalization.CultureInfo.InvariantCulture) + 1)
            .DefaultIfEmpty(0)
            .Max();
        return prefix + next.ToString("D8", System.Globalization.CultureInfo.InvariantCulture);
    }

    /// <summary>Every declaration held for binding, of one owner or of all: those with a name first, then the others in the order written.</summary>
    public static IEnumerable<(string Key, ISchemaObject Declaration)> Of(IReadOnlyAnnotatable declaring, string? owner = null)
    {
        var prefix = owner is null ? DeclarationCodec.Prefix : DeclarationCodec.KeyPrefix(owner);
        return declaring.GetAnnotations()
            .Where(a => a.Name.StartsWith(prefix, StringComparison.Ordinal) && a.Value is ISchemaObject)
            .OrderBy(a => IsHeldKey(a.Name))
            .ThenBy(a => a.Name, StringComparer.Ordinal)
            .Select(a => (a.Name, (ISchemaObject)a.Value!));
    }
}
