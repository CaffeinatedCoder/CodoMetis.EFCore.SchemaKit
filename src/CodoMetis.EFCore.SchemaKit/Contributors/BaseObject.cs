using System.Diagnostics.CodeAnalysis;

namespace CodoMetis.EFCore.SchemaKit;

/// <summary>
/// A kind of object that is EF Core's or the provider's and not SchemaKit's, as far as a declared
/// object can need one: a sequence, a schema, an extension of the database.
/// </summary>
/// <remarks>
/// A kind is a value and no text: it is made once, by the package whose dialect knows it, and
/// handed out, and two kinds are the same when they are the same value. One written anew where a
/// dependency is made is a kind no dialect knows, and an object that needs it is refused.
/// </remarks>
[Experimental(SchemaKitDiagnosticIds.ContributorContract)]
public sealed class BaseObjectKind
{
    /// <summary>A kind of object.</summary>
    /// <param name="name">What one object of the kind is called in a message, in lower case: <c>sequence</c>.</param>
    public BaseObjectKind(string name)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        Name = name;
    }

    /// <summary>What one object of the kind is called in a message: <c>sequence</c>.</summary>
    public string Name { get; }

    /// <inheritdoc />
    public override string ToString() => Name;
}

/// <summary>
/// The kinds of EF Core Relational's own objects that <see cref="SchemaDialect" /> knows. A
/// provider's package has the kinds of its database beside them.
/// </summary>
[Experimental(SchemaKitDiagnosticIds.ContributorContract)]
public static class BaseObjectKinds
{
    /// <summary>
    /// A sequence of the model, declared with <c>HasSequence</c>. It is in a
    /// <see cref="SchemaScope.Schema" />.
    /// </summary>
    /// <remarks>
    /// EF Core has no rename of a sequence: another name is a new sequence and the drop of the old
    /// one, and so is another type, under the name it had. Another schema is a move.
    /// </remarks>
    public static BaseObjectKind Sequence { get; } = new("sequence");

    /// <summary>
    /// A schema something of the model is in: a table, a view or a sequence. It is in the
    /// <see cref="SchemaScope.Database" />.
    /// </summary>
    /// <remarks>
    /// EF Core neither renames nor drops a schema. A default schema that changes is a new schema
    /// and the move of what was in the old one, which stays.
    /// </remarks>
    public static BaseObjectKind Schema { get; } = new("schema");
}

/// <summary>
/// An object of EF Core's or of the provider's, by what it is, where it is and its name. The three
/// together say which one.
/// </summary>
/// <param name="Kind">The kind, as the kernel or the provider's package hands it out.</param>
/// <param name="Scope">
/// Where it is: a schema for a sequence, the database for a schema or an extension. A schema left
/// unsaid is the one an object without one is in.
/// </param>
/// <param name="Name">The name.</param>
[Experimental(SchemaKitDiagnosticIds.ContributorContract)]
public sealed record BaseObject(BaseObjectKind Kind, SchemaScope Scope, Identifier Name)
{
    /// <summary>The object with a schema left unsaid put into the one given, so that two of one schema are equal.</summary>
    internal BaseObject In(Identifier? schema)
        => Scope is SchemaScope.Schema { Name: null } && schema is not null ? this with { Scope = new SchemaScope.Schema(schema) } : this;

    /// <summary>The name with the schema it is in, where the scope says one: <c>billing.numbers</c>.</summary>
    internal string QualifiedName => Scope is SchemaScope.Schema { Name: { } schema } ? $"{schema.Name}.{Name.Name}" : Name.Name;

    /// <summary>As a message names it: <c>the sequence 'billing.numbers'</c>.</summary>
    public override string ToString() => Scope switch
    {
        SchemaScope.Schema { Name: { } schema } => $"the {Kind} '{schema.Name}.{Name.Name}'",
        SchemaScope.Table table                 => $"the {Kind} '{Name.Name}' of the table '{table.Ref}'",
        _                                       => $"the {Kind} '{Name.Name}'",
    };
}

/// <summary>Where an object a declared object needs comes from: <see cref="ISchemaDialect.SourceOf" />.</summary>
[Experimental(SchemaKitDiagnosticIds.ContributorContract)]
public enum BaseObjectSource
{
    /// <summary>
    /// The model has it, and EF Core or the provider creates it. What their operations do to it is
    /// heard of as a <see cref="BaseChange.BaseObjectChanged" />.
    /// </summary>
    Model,

    /// <summary>
    /// The dialect sees to it, by a statement ahead of every other one
    /// (<see cref="ISchemaDialect.Ensure" />), or knows that none is needed.
    /// </summary>
    Ensured,

    /// <summary>
    /// Nothing brings it: the model does not have it, or the dialect does not know its kind. An
    /// object of the context's own model that needs it is refused.
    /// </summary>
    None,
}
