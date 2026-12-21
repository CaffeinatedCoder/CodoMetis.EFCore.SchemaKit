using System.Diagnostics.CodeAnalysis;

namespace CodoMetis.EFCore.SchemaKit;

/// <summary>
/// One schema object a model declares, as a value. Every declaration of every contributor implements
/// it; the kernel stores, reads and routes declarations through it and never switches over a
/// contributor's types.
/// </summary>
/// <remarks>
/// <para>
/// A declaration is stored as one annotation on its entity type, <c>CodoMetis:{Owner}:{hash}</c>;
/// one that is an <see cref="IModelSchemaObject" /> on the model, under a key of its own form.
/// The hash is over <see cref="Kind" /> and <see cref="Name" /> for a named declaration, and over
/// <see cref="Kind" /> and everything <see cref="Write" /> writes outside
/// <see cref="SchemaJsonWriter.Operational" /> for one without a name. Two declarations with the
/// same key cannot both be declared: the second is refused, never taken for a replacement.
/// </para>
/// <para>
/// The name is a declaration's and no other's, on an entity type and on the model: an annotation
/// there named <c>CodoMetis:</c> and two more parts between colons is read as a declaration,
/// whoever wrote it and whatever it holds, and one that is none refuses every migration of its
/// model. A package that keeps an annotation of its own on an entity type or on the model names
/// it otherwise. An annotation of a property is not read.
/// </para>
/// <para>
/// The name is hashed as it is written, for every provider: nothing folds its case. Two
/// declarations are one by their names when the names are equal code point by code point. Whether
/// two names that differ are one name to the database is not a declaration's to say: no database
/// is known where one is written, and it is asked of the dialect when a migration is planned.
/// </para>
/// <para>
/// Owner, kind, property names and the meaning of each written value end up in consumers' model
/// snapshots and stay there. Treat them as a file format.
/// </para>
/// </remarks>
[Experimental(SchemaKitDiagnosticIds.ContributorContract)]
public interface ISchemaObject
{
    /// <summary>The contributor that renders the declaration, and the middle part of its annotation key.</summary>
    string Owner { get; }

    /// <summary>The case of the contributor's union this is, as it is written: <c>$kind</c>.</summary>
    string Kind { get; }

    /// <summary>The explicit name, or null when the name is derived from what the declaration resolves to.</summary>
    string? Name { get; }

    /// <summary>
    /// The resolution epoch the declaration was written under: <c>r</c>. It selects how the kernel
    /// turns the declaration's paths into columns and SQL, so that a snapshot keeps resolving as it
    /// did when it was scaffolded.
    /// </summary>
    int Epoch { get; }

    /// <summary>
    /// Writes everything the declaration holds besides <see cref="Kind" />, <see cref="Name" /> and
    /// <see cref="Epoch" />, which the kernel writes. Always in the same order, and what does not
    /// change the object in the database through <see cref="SchemaJsonWriter.Operational" />.
    /// </summary>
    void Write(SchemaJsonWriter writer);
}

/// <summary>
/// A declaration of the model: an object that belongs to a schema or to the database as a whole
/// and to no table, such as a function, a domain or a type. It is declared on the model and
/// stored as one annotation there, <c>CodoMetis:{Owner}:{hash}</c>, a name that is a
/// declaration's alone on the model as it is on an entity type (<see cref="ISchemaObject" />).
/// </summary>
/// <remarks>
/// <para>
/// On an entity type a name tells two declarations of a kind apart. On the model it does not: two
/// schemas may each hold a function of one name, and a database may keep two functions of one
/// name in one schema and tell them apart by their arguments. So the key of such a declaration
/// is over its kind, its <see cref="Schema" />, its name and its <see cref="Signature" />, and
/// over its kind, both of those and everything it writes that is not operational when it has no
/// name. The kernel writes <c>schema</c> and <c>signature</c> into the stored value, as it writes
/// the name; a declaration does not write properties of those names itself.
/// </para>
/// <para>
/// Both are hashed as they are written, as a name is: nothing folds a schema's case, and no
/// database is known here that could say <c>int</c> and <c>integer</c> are one type. Whether two
/// declarations that differ in either are one object to the database is asked when a migration is
/// planned (#445): a schema left unsaid and the schema it is then in make one object declared
/// twice, refused in the context's own model; two spellings of a schema that the dialect does not
/// keep apart are <c>SK1002</c>; and two spellings of a type in a signature are the contributor's
/// to make one, since only a provider knows its types (slice D of #382, #446). The kernel tells
/// two objects of the model apart by their schema and their name alone, so two that differ only
/// in their signature, two overloads, are refused in the context's own model.
/// </para>
/// </remarks>
[Experimental(SchemaKitDiagnosticIds.ContributorContract)]
public interface IModelSchemaObject : ISchemaObject
{
    /// <summary>
    /// The schema the object is in, as it was written: <c>schema</c>. Null for the schema an
    /// object without one is in, and for an object of the database as a whole.
    /// </summary>
    string? Schema { get; }

    /// <summary>
    /// What the database tells two objects of one name apart by, as it was written:
    /// <c>signature</c>. The types of a routine's arguments, where the database keeps overloads.
    /// Null for a kind the database keeps once under a name; a list without elements is a
    /// signature, of a routine without arguments.
    /// </summary>
    ValueList<string>? Signature { get; }
}

/// <summary>
/// A contributor's declaration union. The static members let the read model rebuild a declaration
/// from its annotation without a service provider, which <c>OnModelCreating</c> and a convention do
/// not have.
/// </summary>
/// <typeparam name="TSelf">The union itself.</typeparam>
[Experimental(SchemaKitDiagnosticIds.ContributorContract)]
public interface ISchemaDeclaration<TSelf> : ISchemaObject
    where TSelf : class, ISchemaDeclaration<TSelf>
{
    /// <summary>
    /// The owner of every declaration of this union: <c>Prefix.Name</c>, with a prefix of the
    /// package's own. A name without a prefix is kept for a declaration every provider's package
    /// can render, and is refused.
    /// </summary>
    static abstract string OwnerId { get; }

    /// <summary>
    /// Rebuilds a declaration from what <see cref="ISchemaObject.Write" /> wrote. It has to read
    /// every property that was written: one left unread is refused, since it would be an option
    /// the declaration silently lost.
    /// </summary>
    /// <param name="header">What the kernel wrote: the kind, the name and the epoch.</param>
    /// <param name="reader">The declaration's own properties.</param>
    static abstract TSelf Read(SchemaDeclarationHeader header, SchemaJsonReader reader);
}

/// <summary>The part of a stored declaration the kernel writes itself.</summary>
/// <param name="Kind">The case of the union: <c>$kind</c>.</param>
/// <param name="Name">The explicit name, or null.</param>
/// <param name="Epoch">The resolution epoch: <c>r</c>.</param>
[Experimental(SchemaKitDiagnosticIds.ContributorContract)]
public sealed record SchemaDeclarationHeader(string Kind, string? Name, int Epoch)
{
    /// <summary>For a declaration of the model, its schema as it was written: <c>schema</c>. Null where there is none, and for a declaration on an entity type.</summary>
    public string? Schema { get; init; }

    /// <summary>For a declaration of the model, its signature as it was written: <c>signature</c>. Null where there is none, and for a declaration on an entity type.</summary>
    public ValueList<string>? Signature { get; init; }
}
