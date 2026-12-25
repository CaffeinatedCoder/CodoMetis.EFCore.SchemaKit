using System.Diagnostics.CodeAnalysis;
using CodoMetis.EFCore.SchemaKit.Infrastructure.Internal;

namespace CodoMetis.EFCore.SchemaKit;

// What a consumer reads when a model is refused for what it declares. Like the read model these
// carry no experimental mark: they are caught and read, not implemented.

/// <summary>One finding about what a model declares, with an id that stays the same across versions.</summary>
/// <remarks>
/// An open base type, not a closed union (#317): a later version adds kinds of findings, and a
/// switch over the kinds needs a case for the ones it does not know, <c>_ =&gt; diagnostic.Message</c>.
/// What every kind has is here: <see cref="Id" />, <see cref="Message" /> and <see cref="Details" />,
/// so a consumer can log or route a finding it has no case for.
/// <para>
/// A package derives the kinds of its own findings, which its contributor's <c>Check</c>
/// answers, through the protected constructor, with an id of the package's own block. The
/// blocks are a thousand each (#44, decided 2026-12-21): <c>SK1xxx</c> the kernel's findings,
/// <c>SK2xxx</c> the analyzer's, <c>SK3xxx</c> the SQL Server package's, <c>SK4xxx</c> the
/// PostgreSQL package's, <c>SK5xxx</c> to <c>SK8xxx</c> for later packages of SchemaKit's
/// repository, and <c>SK9001</c> the contract's experimental mark. A package outside it uses a
/// prefix of its own and never <c>SK</c>. A contributor's finding with an id of the kernel's
/// blocks, <c>SK1xxx</c>, <c>SK2xxx</c> or <c>SK9xxx</c> in any case, is refused.
/// </para>
/// <para>
/// One thing has one name and one format in the <see cref="Details" /> of every kind (#653, decided
/// 2026-12-25), and the property that holds it has the same name:
/// </para>
/// <list type="table">
/// <item><term><c>object</c></term><description>The declared object the finding is about: its owner, its kind, its name and where it is declared, <c>Pg.Index btree 's.ix' on Shop.Cust</c>.</description></item>
/// <item><term><c>table</c></term><description>The table that object is on: <c>s.Cust</c>, or <c>Cust</c> where the model states no schema. Empty for an object of the model.</description></item>
/// <item><term><c>entityType</c>, <c>baseType</c></term><description>An entity type, by the full name EF Core has for it, <c>IReadOnlyTypeBase.Name</c>: <c>Shop.Account</c>, or <c>Shop.Outer+Nested</c> for a nested class.</description></item>
/// <item><term><c>property</c></term><description>A property, by its path in the model: <c>Rank</c>, <c>Address.City</c>.</description></item>
/// <item><term><c>column</c></term><description>A column, by its name in the database.</description></item>
/// <item><term><c>member</c></term><description>A member of a JSON document, by its JSON names below <c>column</c>: <c>Inner.City</c>.</description></item>
/// <item><term><c>storeType</c></term><description>The type of a column or a member as the model has it, and nothing else: <c>nvarchar(50)</c>.</description></item>
/// <item><term><c>reason</c></term><description>Why it is refused, and nothing to do about it.</description></item>
/// <item><term><c>wayOut</c></term><description>What to change in the model.</description></item>
/// </list>
/// <para>
/// A detail with several values joins them with <c>; </c>. A package's kind about one declared
/// object has <c>table</c> and <c>object</c> first and <c>wayOut</c> last, in its constructor and in
/// its details.
/// </para>
/// </remarks>
public abstract partial record SchemaDiagnostic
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
    /// The same finding, said of the declared object whose statement carries it. SchemaKit asks it
    /// of a finding that was attached to a part of a statement (<see cref="SqlFragment.WithFinding" />),
    /// where whoever made it knew the part and not the object.
    /// </summary>
    /// <remarks>
    /// A kind that has a place for them overrides it, <c>this with { Object = declaredObject, Table = table }</c>.
    /// One that does not is reported as it was made, once for each object that carries it. What a
    /// contributor's <c>Check</c> answers is not asked: there the object is known.
    /// </remarks>
    /// <param name="declaredObject">The object as every finding calls one: <c>Pg.Index btree 's.ix' on Shop.Cust</c>.</param>
    /// <param name="table">The table it is on: <c>s.Cust</c>, or <c>Cust</c> where the model states no schema; empty for an object of the model.</param>
    [Experimental(SchemaKitDiagnosticIds.ContributorContract)]
    protected internal virtual SchemaDiagnostic SaidOf(string declaredObject, string table) => this;

    /// <summary>
    /// Two objects of the model take one name where the database keeps a name once. At least one of
    /// them is declared with SchemaKit; the other may be EF Core's own, such as a primary key.
    /// </summary>
    /// <param name="Name">The name both take.</param>
    /// <param name="Namespace">Where the name is taken, in the words of the provider's dialect: <c>the relations of schema 'public'</c>, <c>the constraints of table 'bookings'</c>.</param>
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

    /// <summary>
    /// Two objects of the model take two names that the database may keep as one: whether it does
    /// is a rule of its own, such as a collation, which the model does not state. At least one of
    /// the objects is declared with SchemaKit; the other may be EF Core's own. A collision that
    /// is certain is a <see cref="NameCollision" />.
    /// </summary>
    /// <param name="FirstName">The name the first object takes.</param>
    /// <param name="FirstNamespace">Where it takes it: <c>the indexes of table 'dbo.Orders'</c>.</param>
    /// <param name="First">The first object, as the model declares it.</param>
    /// <param name="SecondName">The name the second object takes.</param>
    /// <param name="SecondNamespace">Where it takes it.</param>
    /// <param name="Second">The second object.</param>
    public sealed record PossibleNameCollision(string FirstName, string FirstNamespace, string First, string SecondName, string SecondNamespace, string Second)
        : SchemaDiagnostic(PossibleNameCollision.DiagnosticId)
    {
        /// <summary>The id of two names that may be one: <c>SK1002</c>.</summary>
        public const string DiagnosticId = "SK1002";

        /// <inheritdoc />
        public override string Message
            => $"{Id}: {First} claims the name '{FirstName}' among {FirstNamespace}, and {Second} the name '{SecondName}' among {SecondNamespace}. " +
               "The database may take the two for one name in one place: whether it does is a rule of its own, such as a collation, " +
               "which the model does not state and nothing but the database says. " +
               "Give one of them a name that differs in more than case, accents, the width of its characters, trailing blanks or a soft hyphen.";

        /// <summary>
        /// <c>firstName</c>, <c>firstNamespace</c>, <c>first</c>, <c>secondName</c>, <c>secondNamespace</c> and
        /// <c>second</c>, as the properties of the same names.
        /// </summary>
        public override IReadOnlyDictionary<string, string> Details => new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["firstName"] = FirstName,
            ["firstNamespace"] = FirstNamespace,
            ["first"] = First,
            ["secondName"] = SecondName,
            ["secondNamespace"] = SecondNamespace,
            ["second"] = Second,
        };
    }

    /// <inheritdoc />
    public sealed override string ToString() => Message;
}

/// <summary>
/// The context's own model declares something the database would refuse, or something no
/// migration can be made of. Every finding of the model is here at once, so they are fixed in one
/// pass, and none is a consequence of another. Thrown where a model is diffed
/// (<c>migrations add</c>, <c>EnsureCreated()</c>, the check for pending changes) and by
/// <c>VerifySchemaKitAsync()</c>.
/// </summary>
public sealed class SchemaValidationException : InvalidOperationException
{
    internal SchemaValidationException(IReadOnlyList<SchemaDiagnostic> diagnostics)
        : base(Text(diagnostics))
        => Diagnostics = diagnostics;

    /// <summary>
    /// The findings: what was found reading the declarations, then objects declared twice or under
    /// one name, names taken twice, what each package finds in its own objects, and last what is
    /// needed and missing or in no order. Of one kind, in the order of the model.
    /// </summary>
    public IReadOnlyList<SchemaDiagnostic> Diagnostics { get; }

    private static string Text(IReadOnlyList<SchemaDiagnostic> diagnostics)
        => diagnostics.Count == 1
            ? diagnostics[0].Message
            : $"The model declares {diagnostics.Count} things that are refused:{Environment.NewLine}"
              + string.Join(Environment.NewLine, diagnostics.Select(diagnostic => diagnostic.Message));
}
