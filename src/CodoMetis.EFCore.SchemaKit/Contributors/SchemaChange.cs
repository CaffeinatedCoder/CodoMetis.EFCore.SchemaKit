using System.Diagnostics.CodeAnalysis;

namespace CodoMetis.EFCore.SchemaKit;

// The closed unions of the contributor contract. A public closed union is closed for the major:
// adding a case breaks every exhaustive switch of a contributor that builds with warnings as
// errors, which is the point of closing it. A new case waits for the next major.

/// <summary>
/// A contributor's answer to a pair of descriptors that are not equal: what it takes to get from
/// the one to the other.
/// </summary>
[Experimental(SchemaKitDiagnosticIds.ContributorContract)]
public closed record SchemaChange
{
    /// <summary>
    /// Nothing: the two differ only in what the database does not hold. The contributor wrote no
    /// statement.
    /// </summary>
    public sealed record None : SchemaChange;

    /// <summary>
    /// The statements the contributor wrote change the object where it is: a rename, a storage
    /// parameter. They run after EF Core's own operations.
    /// </summary>
    public sealed record InPlace : SchemaChange;

    /// <summary>
    /// The object is dropped before EF Core's operations and created after them. The contributor
    /// wrote no statement; the kernel calls <c>Drop</c> and <c>Create</c>.
    /// </summary>
    public sealed record Rebuild : SchemaChange;
}

/// <summary>
/// What an operation of EF Core's on a column or a table does to a schema object that depends on
/// it, as the database behaves and not as one would wish.
/// </summary>
[Experimental(SchemaKitDiagnosticIds.ContributorContract)]
public closed record Impact
{
    /// <summary>The object survives as it is.</summary>
    public sealed record Unaffected : Impact;

    /// <summary>The database renames or moves the object along; SchemaKit emits nothing.</summary>
    public sealed record Follows : Impact;

    /// <summary>
    /// The database drops the object without saying so. SchemaKit creates it again afterwards when
    /// the target model still declares it.
    /// </summary>
    public sealed record Lost : Impact;

    /// <summary>
    /// The object cannot stay as it is through the operation: the operation fails while the object
    /// exists, or it succeeds and leaves the object broken, as the rename of a column does to a
    /// trigger whose body names it. SchemaKit drops the object before and creates it after, even
    /// when it is unchanged.
    /// </summary>
    public sealed record RebuildAround : Impact;
}

/// <summary>
/// An operation of EF Core's own, reduced to what a schema object can depend on. The kernel maps
/// every <c>MigrationOperation</c> type it knows onto one of these or marks it harmless; a type it
/// does not know, on a table with SchemaKit objects, is an error.
/// </summary>
/// <remarks>
/// <para>
/// A contributor is asked about a change in the names of the source model: the names the
/// descriptor it is asked with has. That holds whatever else the migration renames, and whether
/// the operation runs before the rename or after it, so a changed column is the
/// <see cref="Dependency.Column" /> of the same table and the same name.
/// </para>
/// <para>
/// A dialect that says what an operation does (<see cref="ISchemaDialect.EffectOf" />) names
/// things as the operation does, and the kernel tells the change to a contributor in the source's
/// names.
/// </para>
/// </remarks>
[Experimental(SchemaKitDiagnosticIds.ContributorContract)]
public closed record BaseChange
{
    /// <summary>A column got another name.</summary>
    /// <param name="Table">The table, as the source model names it.</param>
    /// <param name="From">The column's name before: the source model's.</param>
    /// <param name="To">The column's name after.</param>
    public sealed record ColumnRenamed(TableRef Table, Identifier From, Identifier To) : BaseChange;

    /// <summary>A column was altered: its type, its nullability, its default, its collation, or something else about it.</summary>
    /// <param name="Table">The table, as the source model names it.</param>
    /// <param name="Column">The column, as the source model names it, also when the migration renames it.</param>
    /// <param name="What">
    /// What the operation changed. A database may take one alteration under an object and refuse
    /// another: SQL Server lets a column become nullable under an index, and refuses to make it
    /// required and to change its type.
    /// </param>
    public sealed record ColumnAltered(TableRef Table, Identifier Column, ColumnAlteration What) : BaseChange;

    /// <summary>A column was dropped.</summary>
    /// <param name="Table">The table, as the source model names it.</param>
    /// <param name="Column">The column, as the source model names it, also when the migration renames it.</param>
    public sealed record ColumnDropped(TableRef Table, Identifier Column) : BaseChange;

    /// <summary>A table got another name within its schema.</summary>
    /// <param name="From">The table before: as the source model names it.</param>
    /// <param name="To">The table after.</param>
    public sealed record TableRenamed(TableRef From, TableRef To) : BaseChange;

    /// <summary>A table moved to another schema.</summary>
    /// <param name="From">The table before: as the source model names it.</param>
    /// <param name="To">The table after.</param>
    public sealed record TableMoved(TableRef From, TableRef To) : BaseChange;

    /// <summary>A table was dropped.</summary>
    /// <param name="Table">The table, as the source model names it.</param>
    public sealed record TableDropped(TableRef Table) : BaseChange;

    /// <summary>
    /// A table was created again under its name and its rows copied over, as SQLite does for a
    /// change it has no <c>ALTER</c> for. Nothing that was attached to the old table is on the new one.
    /// </summary>
    /// <param name="Table">The table, as the source model names it.</param>
    public sealed record TableRebuilt(TableRef Table) : BaseChange;

    /// <summary>
    /// Something happened to an object of EF Core's or of the provider's that is no table and no
    /// column: it was dropped, moved, or altered where it is.
    /// </summary>
    /// <remarks>
    /// <para>
    /// The two sides say which. Without <paramref name="To" /> it was dropped, also when the
    /// migration creates one under the same name again: EF Core writes a sequence whose type
    /// changes that way, and what read the old one does not read the new one by itself. With
    /// another scope or name it was moved or renamed. With the same it was altered in place, or
    /// restarted.
    /// </para>
    /// <para>
    /// What an alteration changed is not said. A contributor whose object stays through one
    /// alteration and not through another answers for both, and the cautious answer rebuilds an
    /// object that did not need it.
    /// </para>
    /// </remarks>
    /// <param name="From">The object before, as the source model names it, also when the migration moves it and alters it.</param>
    /// <param name="To">The object after, or null when it was dropped.</param>
    public sealed record BaseObjectChanged(BaseObject From, BaseObject? To) : BaseChange;
}

/// <summary>
/// What a <c>MigrationOperation</c> does to the database, as far as an object attached to a table
/// can be touched by it. That is the provider's rule: what its generator writes for the operation.
/// </summary>
[Experimental(SchemaKitDiagnosticIds.ContributorContract)]
public closed record OperationEffect
{
    /// <summary>The changes the operation stands for. None: it touches nothing a schema object depends on.</summary>
    /// <param name="List">
    /// The changes, each naming its table and its column as the operation does: as the database has
    /// them when the operation runs. The kernel tells them to a contributor in the source's names.
    /// </param>
    public sealed record Changes(ValueList<BaseChange> List) : OperationEffect;

    /// <summary>
    /// The provider's generator writes no statement for the operation, so the database is left as
    /// it was while the model says otherwise. A migration that holds one is refused when a model
    /// declares an object on one of its tables, or one that needs one of its objects.
    /// </summary>
    /// <param name="Tables">The tables the operation is about, as it names them before and after.</param>
    /// <param name="Objects">The other objects it is about, a sequence for one, as it names them before and after.</param>
    /// <param name="WayOut">What the consumer can write so that the change is written, in a sentence for the refusal.</param>
    public sealed record NotWritten(ValueList<TableRef> Tables, ValueList<BaseObject> Objects, string WayOut) : OperationEffect;

    /// <summary>Nobody has said what an operation of this type does. It is refused when a model declares an object.</summary>
    public sealed record Unknown : OperationEffect;
}

/// <summary>What an operation changed about a column. More than one may hold.</summary>
/// <remarks>
/// The flags are the whole of what changed: where something differs that has no flag of its own,
/// <see cref="Other" /> is set beside the flags of what has one. So a contributor that knows the
/// database takes one alteration under its object asks for that one and no other flag, and is
/// never asked about a default while something else changes that nobody named.
/// </remarks>
[Experimental(SchemaKitDiagnosticIds.ContributorContract)]
[Flags]
public enum ColumnAlteration
{
    /// <summary>Its type: the CLR type, the store type, or a length, precision, scale or character set that is part of it.</summary>
    Type = 1,

    /// <summary>It takes NULL from now on, and did not before.</summary>
    BecomesNullable = 2,

    /// <summary>
    /// It has to have a value from now on, and could be NULL before. EF Core gives such a column
    /// a default for the rows that hold NULL where the model states none, so this mostly comes
    /// with <see cref="Default" />.
    /// </summary>
    BecomesRequired = 4,

    /// <summary>Its default value or default expression. The name of a default's constraint is <see cref="Other" />.</summary>
    Default = 8,

    /// <summary>Its collation.</summary>
    Collation = 16,

    /// <summary>
    /// Something without a flag of its own, also beside one that has it: an annotation, of the
    /// provider's or of EF Core's, a comment, a row version, a computation. It is set as well when
    /// nothing the operation holds differs.
    /// </summary>
    Other = 32,
}

/// <summary>How an object reads a column it depends on. A database treats them unlike when the column changes.</summary>
[Experimental(SchemaKitDiagnosticIds.ContributorContract)]
public enum ColumnRole
{
    /// <summary>The column by itself is a key, an element or an operand of the object.</summary>
    Key,

    /// <summary>An expression of the object reads the column.</summary>
    Expression,

    /// <summary>The object's condition reads the column: the predicate of a partial index or of a constraint.</summary>
    Condition,

    /// <summary>The object carries the column without ordering or comparing by it: an included column of an index.</summary>
    Included,
}

/// <summary>
/// One thing a schema object depends on. EF Core's operations are checked against these: a
/// dependency that is not listed is one the kernel cannot protect.
/// </summary>
[Experimental(SchemaKitDiagnosticIds.ContributorContract)]
public closed record Dependency
{
    /// <summary>A column the object reads. Read in two ways, it is two dependencies.</summary>
    /// <param name="Table">The column's table.</param>
    /// <param name="Name">The column.</param>
    /// <param name="Role">
    /// How the object reads it. The resolver says <see cref="ColumnRole.Key" /> for a column by
    /// itself and <see cref="ColumnRole.Expression" /> for one in a template;
    /// <see cref="SqlFragment.As" /> says the others.
    /// </param>
    public sealed record Column(TableRef Table, Identifier Name, ColumnRole Role = ColumnRole.Key) : Dependency;

    /// <summary>A table as a whole, beyond the columns listed.</summary>
    /// <param name="Ref">The table.</param>
    public sealed record WholeTable(TableRef Ref) : Dependency;

    /// <summary>
    /// Another schema object, which is created before this one and dropped after it. The three
    /// together say which object: a name alone does not where it is unique within a table, as an
    /// index's is on SQL Server.
    /// </summary>
    /// <param name="Owner">The owner of the contributor that renders it.</param>
    /// <param name="Scope">Where it lives, as its descriptor says.</param>
    /// <param name="Name">Its name, as its descriptor says.</param>
    public sealed record SchemaObject(string Owner, SchemaScope Scope, QualifiedName Name) : Dependency
    {
        /// <summary>
        /// The code a consumer declares the object with, <c>modelBuilder.DeclarePostgres(pg => …);</c>,
        /// or nothing. A model that needs the object and does not declare it is refused with it
        /// (<c>SK1005</c>), since the kernel knows what is missing and not what declares it. It is
        /// no part of which object this is, and never compared.
        /// </summary>
        public Operational<string?> DeclaredWith { get; init; }
    }

    /// <summary>
    /// An object of EF Core's or of the provider's that is no table and no column: a sequence, a
    /// schema, an extension of the database such as <c>btree_gist</c>.
    /// </summary>
    /// <remarks>
    /// The dialect says where it comes from (<see cref="ISchemaDialect.SourceOf" />). One that
    /// comes from nowhere, or whose kind the dialect does not know, is refused in the context's own
    /// model: a dependency nobody follows is one the kernel cannot protect.
    /// </remarks>
    /// <param name="Object">The object.</param>
    public sealed record OnBaseObject(BaseObject Object) : Dependency;
}

/// <summary>
/// A kind of name a database keeps apart from its other kinds: the relations of a PostgreSQL
/// schema, the indexes of a SQL Server table. Two names of two kinds never collide.
/// </summary>
/// <remarks>
/// <para>
/// A kind is a value and no text: it is made once, by the package whose database has it, and
/// handed out, and two kinds are the same when they are the same value. A contributor claims
/// under the kinds of its provider's package, which are the ones that package's dialect claims
/// EF Core's own objects under. A kind written anew where a claim is made would be a second
/// namespace nothing else is in, and a collision nobody sees before the database refuses the
/// migration.
/// </para>
/// <para>
/// <see cref="DefaultNameKinds" /> has the kinds of the dialect of a provider without a package.
/// </para>
/// </remarks>
[Experimental(SchemaKitDiagnosticIds.ContributorContract)]
public sealed class NameClaimKind
{
    /// <summary>A kind of name.</summary>
    /// <param name="names">
    /// What the names of this kind are called in a message, in the plural and in lower case:
    /// <c>triggers</c>. A dialect that knows the kind may describe it in more words
    /// (<see cref="ISchemaDialect.Describe" />).
    /// </param>
    public NameClaimKind(string names)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(names);
        Names = names;
    }

    /// <summary>What the names of this kind are called in a message: <c>triggers</c>.</summary>
    public string Names { get; }

    /// <inheritdoc />
    public override string ToString() => Names;
}

/// <summary>
/// The kinds of name the dialect of a provider without a package claims EF Core's own objects
/// under (<see cref="SchemaDialect.Claims" />): a guess at what most databases share. A
/// contributor for such a provider claims under them. A provider's package has kinds of its own,
/// which are its database's.
/// </summary>
[Experimental(SchemaKitDiagnosticIds.ContributorContract)]
public static class DefaultNameKinds
{
    /// <summary>What is named within a schema: a table, a sequence.</summary>
    public static NameClaimKind Relation { get; } = new("tables and sequences");

    /// <summary>An index, named within its table.</summary>
    public static NameClaimKind Index { get; } = new("indexes");

    /// <summary>A constraint, named within its table: a key, a foreign key, a check constraint.</summary>
    public static NameClaimKind Constraint { get; } = new("constraints");
}

/// <summary>
/// A name an object takes, and the namespace it takes it in: a kind of name, and where names of
/// that kind are kept once. Which names collide is the database's rule: on PostgreSQL an index
/// name is unique within its schema and a constraint name within its table, and an exclusion
/// constraint claims both, since its backing index is a relation; on SQL Server an index is named
/// within its table and a constraint within its schema; on SQLite a table and an index share the
/// whole database.
/// </summary>
/// <remarks>
/// Two claims are in one namespace when their kinds are the same value and their scopes are the
/// same table, the same schema, or both the database. Whether two names in one namespace are one
/// name is the dialect's to say (<see cref="ISchemaDialect.Compare" />), and so is whether two
/// schemas or two tables are.
/// </remarks>
/// <param name="Kind">The kind of name, as the provider's package hands it out.</param>
/// <param name="Scope">Where a name of that kind is kept once: a table, a schema, or the database.</param>
/// <param name="Name">The name.</param>
[Experimental(SchemaKitDiagnosticIds.ContributorContract)]
public sealed record NameClaim(NameClaimKind Kind, SchemaScope Scope, Identifier Name);

/// <summary>Where a contributor's operations go relative to EF Core's own.</summary>
[Experimental(SchemaKitDiagnosticIds.ContributorContract)]
public closed record SchemaPlacement
{
    private sealed record BeforeTablesCase : SchemaPlacement;

    private sealed record AfterTablesCase(int Order) : SchemaPlacement;

    /// <summary>
    /// Created and changed before EF Core's first <c>CREATE TABLE</c> and before it adds or alters a
    /// column, and behind the schemas, the sequences and the extensions of the model it creates in
    /// the same migration; dropped after everything else: what a table's columns are made of, such
    /// as a domain.
    /// </summary>
    public static SchemaPlacement BeforeTables { get; } = new BeforeTablesCase();

    /// <summary>
    /// Dropped before EF Core's operations and created after them: what is attached to a table.
    /// </summary>
    /// <param name="order">The place among the contributors that come after the tables; lower is created earlier and dropped later.</param>
    public static SchemaPlacement AfterTables(int order) => new AfterTablesCase(order);

    /// <summary>Whether the contributor's objects are what tables are made of.</summary>
    internal bool IsBeforeTables => this is BeforeTablesCase;

    /// <summary>The creation order across contributors; drops run in the reverse.</summary>
    internal long Rank => this switch
    {
        BeforeTablesCase  => long.MinValue,
        AfterTablesCase a => a.Order,
    };
}
