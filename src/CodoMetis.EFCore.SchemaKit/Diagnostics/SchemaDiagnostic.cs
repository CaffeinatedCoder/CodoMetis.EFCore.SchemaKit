namespace CodoMetis.EFCore.SchemaKit;

// What a consumer reads when a model is refused for what it declares. Like the read model these
// carry no experimental mark: they are caught and read, not implemented.

/// <summary>One finding about what a model declares, with an id that stays the same across versions.</summary>
/// <remarks>
/// An open base type, not a closed union (#317): a later version adds kinds of findings, and a
/// switch over the kinds needs a case for the ones it does not know, <c>_ =&gt; diagnostic.Message</c>.
/// What every kind has is here: <see cref="Id" />, <see cref="Message" /> and <see cref="Details" />,
/// so a consumer can log or route a finding it has no case for.
/// </remarks>
public abstract record SchemaDiagnostic
{
    /// <summary>A kind of finding, with its id.</summary>
    /// <param name="id">The kind's id, such as <c>SK1001</c>: permanent once it ships.</param>
    protected SchemaDiagnostic(string id)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(id);
        Id = id;
    }

    /// <summary>The kind's id, such as <c>SK1001</c>. It names the kind, and stays the same across versions.</summary>
    public string Id { get; }

    /// <summary>The finding in words, starting with its id.</summary>
    public abstract string Message { get; }

    /// <summary>
    /// What the finding is about, by name: the same values the kind's own properties hold, for a
    /// reader that has no case for the kind. The names of a kind's details stay the same across
    /// versions, as its id does.
    /// </summary>
    public abstract IReadOnlyDictionary<string, string> Details { get; }

    /// <summary>
    /// Two objects of the model take one name where the database keeps a name once. At least one of
    /// them is declared with SchemaKit; the other may be EF Core's own, such as a primary key.
    /// </summary>
    /// <param name="Name">The name both take.</param>
    /// <param name="Namespace">Where the name is taken: <c>the relations of schema 'public'</c>, <c>the constraints of table 'bookings'</c>.</param>
    /// <param name="First">The first object, as the model declares it.</param>
    /// <param name="Second">The second.</param>
    public sealed record NameCollision(string Name, string Namespace, string First, string Second) : SchemaDiagnostic(NameCollision.DiagnosticId)
    {
        /// <summary>The id of a name collision: <c>SK1001</c>.</summary>
        public const string DiagnosticId = "SK1001";

        /// <inheritdoc />
        public override string Message
            => $"{Id}: {First} and {Second} both claim the name '{Name}' among {Namespace}. " +
               "The database keeps a name once there: give one of them another name.";

        /// <summary><c>name</c>, <c>namespace</c>, <c>first</c> and <c>second</c>, as the properties of the same names.</summary>
        public override IReadOnlyDictionary<string, string> Details => new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["name"] = Name,
            ["namespace"] = Namespace,
            ["first"] = First,
            ["second"] = Second,
        };
    }

    /// <inheritdoc />
    public sealed override string ToString() => Message;
}

/// <summary>
/// The model a migration leads to declares something the database would refuse. Every finding of
/// the model is here at once, so they are fixed in one pass.
/// </summary>
public sealed class SchemaValidationException : InvalidOperationException
{
    internal SchemaValidationException(IReadOnlyList<SchemaDiagnostic> diagnostics)
        : base(Text(diagnostics))
        => Diagnostics = diagnostics;

    /// <summary>The findings, in the order of the model.</summary>
    public IReadOnlyList<SchemaDiagnostic> Diagnostics { get; }

    private static string Text(IReadOnlyList<SchemaDiagnostic> diagnostics)
        => diagnostics.Count == 1
            ? diagnostics[0].Message
            : $"The model declares {diagnostics.Count} things the database would refuse:{Environment.NewLine}"
              + string.Join(Environment.NewLine, diagnostics.Select(diagnostic => diagnostic.Message));
}
