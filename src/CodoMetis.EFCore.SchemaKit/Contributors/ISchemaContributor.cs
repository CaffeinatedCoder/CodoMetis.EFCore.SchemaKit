using System.Diagnostics.CodeAnalysis;
using System.Reflection;
using CodoMetis.EFCore.SchemaKit.Infrastructure.Internal;
using CodoMetis.EFCore.SchemaKit.Migrations.Internal;
using CodoMetis.EFCore.SchemaKit.Resolution.Internal;
using Microsoft.EntityFrameworkCore.Metadata;

namespace CodoMetis.EFCore.SchemaKit;

// The pipeline, one type per stage:
//
//   declaration (ISchemaObject: paths, typed options)        what the model says
//     → descriptor (ISchemaDescriptor: identifiers, SQL)      Resolve, through SchemaResolver
//     → statements (SchemaSql)                                Create / Drop / Plan
//     → MigrationOperation (SqlOperation)                     the kernel, never a contributor
//
// Create receives only the descriptor, which holds resolved identifiers and fragments, so a
// contributor cannot render a path the resolver did not see; and SchemaSql accepts only values that
// went through the dialect, so it cannot render a name the dialect did not see.

/// <summary>
/// A resolved declaration: what the database will hold, and what the differ compares. Two equal
/// descriptors are the same object; two that are equal but for the name are a rename.
/// </summary>
/// <remarks>
/// Implement it as a record whose members all compare by value (<see cref="ValueList{T}" /> for a
/// list, <see cref="Operational{T}" /> for what must not be compared). With reference equality the
/// differ would drop and create the object on every diff.
/// </remarks>
[Experimental(SchemaKitDiagnosticIds.ContributorContract)]
public interface ISchemaDescriptor
{
    /// <summary>Where the object lives: in a table, in a schema, or in the database as a whole.</summary>
    SchemaScope Scope { get; }

    /// <summary>
    /// The object's name. The schema part is set for a kind the database names within a schema and
    /// null for one it names within its table. It agrees with <see cref="Scope" />: the scope's
    /// schema for <see cref="SchemaScope.Schema" />, null or the table's schema for
    /// <see cref="SchemaScope.Table" /> (a PostgreSQL index is named in its table's schema), null
    /// for <see cref="SchemaScope.Database" />. <see cref="SchemaContributor{TDeclaration,TDescriptor}" />
    /// refuses a descriptor whose two disagree.
    /// </summary>
    QualifiedName Name { get; }

    /// <summary>
    /// Everything the object depends on. EF Core's operations are checked against this list and
    /// <see cref="ISchemaContributor.ImpactOf" /> is asked about each match, so a dependency left
    /// out is an operation that can remove or break the object unnoticed.
    /// </summary>
    ValueList<Dependency> Dependencies { get; }

    /// <summary>The same object under another name, for telling a rename from a change.</summary>
    ISchemaDescriptor WithName(QualifiedName name);
}

/// <summary>
/// What adds one kind of schema object to migrations. The kernel holds a list of these and routes
/// each declaration by <see cref="ISchemaObject.Owner" />; it never looks into a contributor's types,
/// and a contributor never sees another's.
/// </summary>
/// <remarks>
/// Derive from <see cref="SchemaContributor{TDeclaration, TDescriptor}" />, which is this interface
/// typed over one declaration union and one descriptor. A class that implements the interface
/// itself is refused when it is registered: the base class is where an answer is checked before
/// the kernel acts on it. Every member is mandatory on purpose: an
/// optional hook is one a contributor compiled against an older contract does not have, and the
/// kernel would take its absence for "nothing to do".
/// </remarks>
[Experimental(SchemaKitDiagnosticIds.ContributorContract)]
public interface ISchemaContributor
{
    /// <summary>
    /// The owner of the declarations this contributor renders: the middle part of their annotation
    /// keys, <c>CodoMetis:{Owner}:{hash}</c>. Permanent once a snapshot holds it.
    /// </summary>
    string Owner { get; }

    /// <summary>Where this contributor's operations go relative to EF Core's own.</summary>
    SchemaPlacement Placement { get; }

    /// <summary>Turns a declaration into what the database will hold, for one side of a diff.</summary>
    ISchemaDescriptor Resolve(ISchemaObject declaration, SchemaResolver resolver);

    /// <summary>Writes the statements that create the object.</summary>
    void Create(ISchemaDescriptor descriptor, SchemaSql sql);

    /// <summary>Writes the statements that drop the object. A drop names the object and never says <c>IF EXISTS</c>.</summary>
    void Drop(ISchemaDescriptor descriptor, SchemaSql sql);

    /// <summary>
    /// Decides what it takes to get from <paramref name="from" /> to <paramref name="to" />, two
    /// descriptors of the same object that are not equal. For <see cref="SchemaChange.InPlace" /> it
    /// writes the statements into <paramref name="sql" />; for the other answers it writes none.
    /// </summary>
    SchemaChange Plan(ISchemaDescriptor from, ISchemaDescriptor to, SchemaSql sql);

    /// <summary>
    /// What <paramref name="change" />, an operation of EF Core's on something the object depends
    /// on, does to the object in the database.
    /// </summary>
    Impact ImpactOf(ISchemaDescriptor descriptor, BaseChange change);

    /// <summary>The namespaces the object's name occupies.</summary>
    IEnumerable<NameClaim> Claims(ISchemaDescriptor descriptor);
}

/// <summary>
/// What <see cref="SchemaContributor{TDeclaration, TDescriptor}" /> is built from. A record, so a
/// service added to it later breaks no contributor's constructor.
/// </summary>
[Experimental(SchemaKitDiagnosticIds.ContributorContract)]
public sealed record SchemaContributorDependencies;

/// <summary>
/// The base a contributor derives from: typed over its own closed declaration union and its own
/// descriptor, so its switches are exhaustive and a new case is a compile error in each of them.
/// </summary>
/// <typeparam name="TDeclaration">The contributor's declaration union.</typeparam>
/// <typeparam name="TDescriptor">Its descriptor, a record: the differ compares descriptors by value.</typeparam>
[Experimental(SchemaKitDiagnosticIds.ContributorContract)]
public abstract class SchemaContributor<TDeclaration, TDescriptor> : ISchemaContributor, IDeclarationSource
    where TDeclaration : class, ISchemaDeclaration<TDeclaration>
    where TDescriptor : class, ISchemaDescriptor
{
    /// <summary>
    /// Refuses a descriptor type that is not a record. C# cannot constrain a type argument to one,
    /// and a descriptor that compares by reference never equals its counterpart on the other side
    /// of a diff: every migration would drop and create the object.
    /// </summary>
    /// <param name="dependencies">The services a contributor is built from.</param>
    protected SchemaContributor(SchemaContributorDependencies dependencies)
    {
        ArgumentNullException.ThrowIfNull(dependencies);
        Dependencies = dependencies;

        if (typeof(TDescriptor).GetProperty("EqualityContract", BindingFlags.Instance | BindingFlags.NonPublic) is null)
            throw new InvalidOperationException(SchemaKitStrings.DescriptorIsNotARecord(GetType(), typeof(TDescriptor)));
    }

    /// <summary>The services this contributor was built from.</summary>
    protected SchemaContributorDependencies Dependencies { get; }

    /// <inheritdoc />
    public string Owner => TDeclaration.OwnerId;

    /// <inheritdoc />
    public abstract SchemaPlacement Placement { get; }

    /// <inheritdoc cref="ISchemaContributor.Resolve" />
    protected abstract TDescriptor Resolve(TDeclaration declaration, SchemaResolver resolver);

    /// <summary>
    /// Whether an object of this contributor may name itself among its dependencies, as a
    /// <see cref="Dependency.SchemaObject" /> with its own owner, scope and name. A recursive
    /// function does, and says so here. A view that reads itself is refused by the database when
    /// it is created, so by default such a descriptor is refused where <c>Resolve</c> answers it.
    /// </summary>
    protected virtual bool MayNeedItself => false;

    /// <inheritdoc cref="ISchemaContributor.Create" />
    protected abstract void Create(TDescriptor descriptor, SchemaSql sql);

    /// <inheritdoc cref="ISchemaContributor.Drop" />
    protected abstract void Drop(TDescriptor descriptor, SchemaSql sql);

    /// <inheritdoc cref="ISchemaContributor.Plan" />
    protected abstract SchemaChange Plan(TDescriptor from, TDescriptor to, SchemaSql sql);

    /// <inheritdoc cref="ISchemaContributor.ImpactOf" />
    protected abstract Impact ImpactOf(TDescriptor descriptor, BaseChange change);

    /// <inheritdoc cref="ISchemaContributor.Claims" />
    protected abstract IEnumerable<NameClaim> Claims(TDescriptor descriptor);

    ISchemaDescriptor ISchemaContributor.Resolve(ISchemaObject declaration, SchemaResolver resolver)
    {
        ArgumentNullException.ThrowIfNull(resolver);
        var descriptor = Resolve(Own<TDeclaration>(declaration), resolver)
                         ?? throw new InvalidOperationException(SchemaKitStrings.ResolveReturnedNull(GetType()));

        // The kernel's order and its check that a dependency is declared both pass over an object
        // that names itself, which a recursive function may. A descriptor that does so without
        // saying it may reached the database and was refused there, at apply on a new one (#319).
        if (!MayNeedItself && descriptor.Dependencies.OfType<Dependency.SchemaObject>().Any(needed =>
                needed.Owner == Owner && needed.Scope == descriptor.Scope && needed.Name == descriptor.Name))
            throw new InvalidOperationException(SchemaKitStrings.DescriptorNeedsItself(GetType(), descriptor.Name));

        // The kernel names an object by its name, and matches a dependency by scope and name
        // together: a schema held in the scope alone would make two objects of two schemas one
        // line of the verifier's report, and a dependency written with the schema would find
        // nothing (#312).
        if (!Agree(descriptor.Scope, descriptor.Name))
            throw new InvalidOperationException(SchemaKitStrings.ScopeAndNameDisagree(GetType(), descriptor.Name, descriptor.Scope));

        return descriptor;
    }

    /// <summary>Whether a name says what its scope says of the schema: <see cref="ISchemaDescriptor.Name" />.</summary>
    private static bool Agree(SchemaScope scope, QualifiedName name) => scope switch
    {
        SchemaScope.Schema schema => name.Schema == schema.Name,
        SchemaScope.Table table   => name.Schema is null || name.Schema == table.Ref.Schema,
        SchemaScope.Database      => name.Schema is null,
        null                      => false,
    };

    void ISchemaContributor.Create(ISchemaDescriptor descriptor, SchemaSql sql)
    {
        ArgumentNullException.ThrowIfNull(sql);
        Create(Own<TDescriptor>(descriptor), sql);
    }

    void ISchemaContributor.Drop(ISchemaDescriptor descriptor, SchemaSql sql)
    {
        ArgumentNullException.ThrowIfNull(sql);
        Drop(Own<TDescriptor>(descriptor), sql);
    }

    SchemaChange ISchemaContributor.Plan(ISchemaDescriptor from, ISchemaDescriptor to, SchemaSql sql)
    {
        ArgumentNullException.ThrowIfNull(sql);

        // The answer and the statements have to agree, or a change is lost in one of two ways: an
        // InPlace with nothing written changes nothing, and statements beside a Rebuild or a None
        // would be thrown away by a kernel that believed the answer.
        var before = sql.Operations.Count;
        var change = Plan(Own<TDescriptor>(from), Own<TDescriptor>(to), sql)
                     ?? throw new InvalidOperationException(SchemaKitStrings.PlanReturnedNull(GetType()));
        var written = sql.Operations.Count - before;

        if (change is SchemaChange.InPlace && written == 0)
            throw new InvalidOperationException(SchemaKitStrings.InPlaceWithoutStatements(GetType(), to.Name));
        if (change is not SchemaChange.InPlace && written > 0)
            throw new InvalidOperationException(SchemaKitStrings.StatementsWithoutInPlace(GetType(), to.Name, change.GetType().Name));

        return change;
    }

    Impact ISchemaContributor.ImpactOf(ISchemaDescriptor descriptor, BaseChange change)
    {
        ArgumentNullException.ThrowIfNull(change);
        return ImpactOf(Own<TDescriptor>(descriptor), change)
               ?? throw new InvalidOperationException(SchemaKitStrings.ImpactReturnedNull(GetType()));
    }

    IEnumerable<NameClaim> ISchemaContributor.Claims(ISchemaDescriptor descriptor)
        => Claims(Own<TDescriptor>(descriptor))
           ?? throw new InvalidOperationException(SchemaKitStrings.ClaimsReturnedNull(GetType()));

    IReadOnlyList<ISchemaObject> IDeclarationSource.Declarations(IReadOnlyEntityType entityType)
        => entityType.GetDeclarations<TDeclaration>();

    private T Own<T>(object? value) where T : class
    {
        ArgumentNullException.ThrowIfNull(value);
        return value as T ?? throw new InvalidOperationException(SchemaKitStrings.RoutedToTheWrongContributor(value.GetType(), Owner, typeof(T)));
    }
}

/// <summary>
/// What a contributor's <c>Resolve</c> is handed: the table the declaration is on, the dialect, and
/// a statement builder for composing the descriptor's fragments. The kernel implements it, the same
/// way for both sides of a diff.
/// </summary>
/// <remarks>
/// Every fragment it returns records what it reads (<see cref="SqlFragment.Dependencies" />), which
/// is what a descriptor lists as its dependencies.
/// </remarks>
[Experimental(SchemaKitDiagnosticIds.ContributorContract)]
public abstract class SchemaResolver
{
    // Only the kernel resolves: a resolver of someone else's could answer the two sides of a diff
    // differently, which is the one thing a resolver must never do.
    private protected SchemaResolver()
    {
    }

    /// <summary>The table the declaring entity type is mapped to.</summary>
    public abstract TableRef Table { get; }

    /// <summary>The dialect the descriptor's names and fragments are made with.</summary>
    public abstract ISchemaDialect Dialect { get; }

    /// <summary>The table a default name is built from: <see cref="Table" />, unless the resolver answers under a rename.</summary>
    private protected virtual TableRef NamedAfter => Table;

    /// <summary>The name a declaration states, as this table's object takes it.</summary>
    private protected virtual string Declared(string name) => name;

    /// <summary>For composing the descriptor's fragments. Statements written to it go nowhere.</summary>
    public SchemaSql Sql => field ??= new SchemaSql(Dialect);

    /// <summary>
    /// The column a property path has in <see cref="Table" />, delimited: <c>Name</c>,
    /// <c>Address.City</c> through a complex property, or <c>Email.Value</c> where <c>Email</c> has
    /// a converter that stores the type of <c>Value</c>.
    /// </summary>
    /// <param name="path">The property names from the entity type down, separated by dots.</param>
    /// <exception cref="InvalidOperationException">The path names no property, or one with no column in the table.</exception>
    public abstract SqlFragment Column(string path);

    /// <summary>
    /// The SQL of a template in <see cref="Table" />: its text as written, and each column it
    /// reads by a path as that path's column, delimited.
    /// </summary>
    /// <remarks>
    /// The fragment reads the columns of its paths. Where a segment is SQL written by hand it reads
    /// every column of the table besides: a column such SQL names directly cannot be seen, so
    /// nothing less would be safe to assume.
    /// </remarks>
    /// <param name="template">The SQL, as the declaration holds it.</param>
    /// <exception cref="InvalidOperationException">A path names no property, or one with no column in the table.</exception>
    public abstract SqlFragment Template(SqlTemplate template);

    /// <summary>
    /// The store type of a property path's column, as the model states it: <c>integer</c>,
    /// <c>character varying(50)</c>, <c>daterange</c>. For what the database decides by the type
    /// of a column and not by its name, such as which operator classes it has.
    /// </summary>
    /// <remarks>
    /// It is the model's fact, not the CLR type's: a converter, <c>HasColumnType</c> or a provider's
    /// plugin decides it, and a snapshot records it.
    /// </remarks>
    /// <param name="path">The property names from the entity type down, separated by dots.</param>
    /// <exception cref="InvalidOperationException">The path names no property, or one with no column in the table.</exception>
    public abstract string StoreType(string path);

    /// <summary>
    /// The collation a property path's column states, as the model states it, or null where the
    /// column states none: <c>C</c> for a property configured with <c>UseCollation("C")</c>. For
    /// what the database decides by a column's collation, such as whether a key that names one
    /// names the column's own.
    /// </summary>
    /// <remarks>
    /// The column's own statement alone, asked of the declared property in <see cref="Table" />.
    /// Null is not a name: a column that states none has the collation of its type, which the
    /// database decides, and a collation the model states for the whole database is not one the
    /// column states. A member of a JSON document and the document itself have no column of their
    /// own, and state none. A snapshot records the property's collation, so both sides answer
    /// alike, also under the renames of a diff.
    /// </remarks>
    /// <param name="path">The property names from the entity type down, separated by dots.</param>
    /// <exception cref="InvalidOperationException">
    /// The path names no property, or one with no column in the table, or a member of a JSON
    /// document that the model gives a collation, which the database does not hold.
    /// </exception>
    public abstract string? Collation(string path);

    /// <summary>
    /// The declared name, or the default <c>{prefix}_{table}_{parts}</c>. Either is checked by the
    /// dialect, so a name the database would shorten is refused here.
    /// </summary>
    /// <remarks>
    /// A column contributes its name and a template its letters and digits, with a column's name in
    /// place of each placeholder. The default name therefore does not change when the SQL of a part
    /// is rendered differently.
    /// </remarks>
    /// <param name="declared">The explicit name, or null.</param>
    /// <param name="prefix">What names of this kind begin with, such as <c>IX</c> or <c>EX</c>.</param>
    /// <param name="parts">The fragments the object is made of, in their order.</param>
    public Identifier Name(string? declared, string prefix, IEnumerable<SqlFragment> parts)
    {
        ArgumentException.ThrowIfNullOrEmpty(prefix);
        ArgumentNullException.ThrowIfNull(parts);
        if (declared is not null) return Dialect.Identifier(Declared(declared));

        var tokens = parts.Select(part => part.NameToken ?? NameTokens.Of(part.Text));
        return Dialect.Identifier(string.Join("_", [prefix, NamedAfter.Name.Name, .. tokens]));
    }
}
