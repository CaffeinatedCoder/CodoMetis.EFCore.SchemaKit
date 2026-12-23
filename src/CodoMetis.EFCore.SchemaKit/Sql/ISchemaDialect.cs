using System.Diagnostics.CodeAnalysis;
using System.Text.RegularExpressions;
using CodoMetis.EFCore.SchemaKit.Infrastructure.Internal;
using CodoMetis.EFCore.SchemaKit.Resolution.Internal;
using Microsoft.EntityFrameworkCore.Metadata;
using Microsoft.EntityFrameworkCore.Storage;

namespace CodoMetis.EFCore.SchemaKit;

/// <summary>
/// The provider's spellings: how a name is checked and delimited, how a statement ends, how a string
/// becomes a literal. It is the only place that turns text into the values a statement is built from.
/// </summary>
[Experimental(SchemaKitDiagnosticIds.ContributorContract)]
public interface ISchemaDialect
{
    /// <summary>
    /// Checks a name and wraps it. A name the database would refuse or, worse, shorten without a
    /// word is returned all the same, with a finding against it (<see cref="CodoMetis.EFCore.SchemaKit.Identifier.Finding" />).
    /// </summary>
    /// <remarks>
    /// It is not thrown, since the dialect does not know whose name it is handed: an object of a
    /// snapshot, or a column of a table EF Core drops, has the name the database has, and refused
    /// there no migration could leave it (#545). SchemaKit refuses the context's own model for a
    /// name with a finding that would create an object.
    /// </remarks>
    Identifier Identifier(string name);

    /// <summary>
    /// Wraps a name the database defines and writes where an identifier stands: an operator
    /// class, an access method, a filegroup, a function. A collation is asked for by
    /// <see cref="Collation" />.
    /// </summary>
    SqlName Name(string name);

    /// <summary>
    /// Wraps the name of a collation, as it is written behind <c>COLLATE</c>. A member of its
    /// own, since a database may write a collation otherwise than its other names: SQL Server
    /// refuses one in brackets (Msg 102) and takes a filegroup in brackets alone (Msg 156).
    /// </summary>
    /// <param name="name">The collation's name, as the database has it.</param>
    SqlName Collation(string name);

    /// <summary>Checks an operator against the dialect's operator grammar and wraps it.</summary>
    SqlOperator Operator(string token);

    /// <summary>A string literal, escaped as the provider escapes it. For messages and values, never for names.</summary>
    SqlFragment Literal(string value);

    /// <summary>
    /// A string literal of the provider's Unicode or non-Unicode string type: on SQL Server
    /// <c>N'…'</c> or <c>'…'</c>, which a JSON path in the provider's queries is (#343). A provider
    /// with one string type writes the same literal for both.
    /// </summary>
    /// <param name="value">The text.</param>
    /// <param name="unicode">False for the provider's non-Unicode string type.</param>
    SqlFragment Literal(string value, bool unicode) => Literal(value);

    /// <summary>
    /// A statement as one string constant of the provider's, for a database that runs a statement
    /// it is handed as a string, such as SQL Server's <c>EXEC</c>: every character the constant
    /// would end at escaped, and the line breaks inside it. <see cref="SchemaSql.StatementConstant" />
    /// asks it, of a statement it has checked, and hands the answer on as a fragment that reads
    /// what the statement reads.
    /// </summary>
    /// <remarks>
    /// The answer is the database's rule for a constant, and holds whatever the statement holds:
    /// a constant the database reads otherwise than it was written runs another statement, or
    /// none. A dialect that does not know it refuses, as the kernel's own does. Text the
    /// provider's constant may not carry on every way a migration is applied is written as it is,
    /// and <see cref="AgainstAConstant" /> says what is against it: refused here, a snapshot that
    /// holds such text could not be left, since the way back writes it (#540).
    /// </remarks>
    /// <param name="statement">The statement's text, without a terminator.</param>
    /// <returns>The constant, as it is written into a statement.</returns>
    string StatementConstant(string statement);

    /// <summary>
    /// What is against a statement as a string constant, or null: a finding of the package's own
    /// kind, for text that would be another statement on some way a migration is applied. It is
    /// reported of the context's own model, and a snapshot's statement is written all the same.
    /// </summary>
    /// <param name="statement">The statement's text, as <see cref="StatementConstant" /> is handed it.</param>
    SchemaDiagnostic? AgainstAConstant(string statement) => null;

    /// <summary>
    /// A whole statement as every way of applying a migration carries it. EF Core writes a
    /// statement into the migration's code, and a provider's generator into a script, and either
    /// may change a character inside a quote or end at it (issue 541). A dialect whose database
    /// can say the same text otherwise writes it so here: PostgreSQL's writes a literal with a
    /// line break in it as an escape string. <see cref="SchemaSql.Statement" /> asks it last, of
    /// the statement with its terminator.
    /// </summary>
    /// <remarks>
    /// The answer is the same statement to the database, whatever the statement holds, and one
    /// that needs nothing is handed back as it is: what changes here is written into every new
    /// migration. A text the database cannot say otherwise stays, and the contributor's
    /// <c>Check</c> refuses it with the reason. As it is by default.
    /// </remarks>
    /// <param name="statement">The statement's text, with its terminator.</param>
    /// <returns>The statement, as the migration holds it.</returns>
    string Carried(string statement) => statement;

    /// <summary>The identifier as it is written into a statement.</summary>
    string Delimit(Identifier identifier);

    /// <summary>
    /// The name as it is written into a statement, which is what the name says of itself
    /// (<see cref="SqlName.IsBare" />): as it is, or delimited.
    /// </summary>
    string Delimit(SqlName name);

    /// <summary>
    /// A store type as it is written into a statement, such as the target of a cast:
    /// <c>integer</c>, <c>numeric(10,2)</c>, <c>timestamp with time zone</c>. Checked against the
    /// dialect's grammar for one, and refused when it is anything else.
    /// </summary>
    /// <param name="storeType">The type, as a model's type mapping states it.</param>
    SqlFragment TypeName(string storeType);

    /// <summary>
    /// What a member of a JSON document is in SQL, written as the provider's queries write it:
    /// an index serves only a query whose expression is the index's own.
    /// </summary>
    /// <remarks>
    /// The kernel's resolver calls it for a path that goes into a complex property mapped to a
    /// JSON column, and hands on the answer as an expression that reads the document's column.
    /// Whether an object may hold the expression is the object's to say, not this method's: a
    /// cast an index refuses is one a trigger may read.
    /// </remarks>
    /// <param name="member">The member.</param>
    /// <param name="sql">What the expression is composed with.</param>
    SqlFragment JsonMember(JsonMember member, SchemaSql sql);

    /// <summary>What ends a statement. <see cref="SchemaSql" /> appends it to every one.</summary>
    string StatementTerminator { get; }

    /// <summary>
    /// Where an object that a declared one needs comes from: the model has it, this dialect sees to
    /// it, or nothing does. Asked of everything the objects of the context's own model list as a
    /// <see cref="Dependency.OnBaseObject" />, by the planner on either side of a diff and by the
    /// verifier.
    /// </summary>
    /// <remarks>
    /// A kind the dialect does not know is <see cref="BaseObjectSource.None" />, never a guess: an
    /// object said to be followed that nobody follows is dropped, or left broken, without a word.
    /// </remarks>
    /// <param name="needed">The object.</param>
    /// <param name="model">The model the object that needs it is declared in.</param>
    BaseObjectSource SourceOf(BaseObject needed, IRelationalModel model);

    /// <summary>
    /// Writes what makes an object present that <see cref="SourceOf" /> answers
    /// <see cref="BaseObjectSource.Ensured" /> for. The kernel calls it once per object and
    /// migration, ahead of every other statement, for what a created object needs, and for what one
    /// that stays needs now and did not before.
    /// </summary>
    /// <remarks>
    /// Whether anything has to be written is the provider's to say: a model may state that an
    /// extension is installed some other way.
    /// </remarks>
    /// <param name="needed">The object.</param>
    /// <param name="model">The model the migration leads to.</param>
    /// <param name="sql">Where the statement goes, if there is one.</param>
    void Ensure(BaseObject needed, IReadOnlyModel model, SchemaSql sql);

    /// <summary>
    /// The namespaces the name of one of EF Core's own objects occupies in this database. A declared
    /// object that claims the same name in one of them collides with it.
    /// </summary>
    /// <param name="kind">What the object is.</param>
    /// <param name="table">The table it belongs to; for a table or a sequence, the object itself.</param>
    /// <param name="name">Its name.</param>
    IEnumerable<NameClaim> Claims(SchemaModelObject kind, TableRef table, Identifier name);

    /// <summary>
    /// The names the provider's model takes beyond the kinds of <see cref="SchemaModelObject" />,
    /// which the kernel reads itself and asks <see cref="Claims" /> about: a default constraint
    /// with a name on SQL Server. Each is compared as EF Core's own are, so a declared object that
    /// claims one of them collides with it.
    /// </summary>
    /// <remarks>
    /// Read from the relational model as the provider's generator reads it: a name nothing
    /// creates is no name taken. Asked of the context's own model, and of the model a migration
    /// leads to when a declared object is renamed in place.
    /// </remarks>
    /// <param name="model">The relational model.</param>
    IEnumerable<ProviderNameClaim> ProviderClaims(IRelationalModel model);

    /// <summary>
    /// Whether two names are one name to this database: one, two, or not decided without the
    /// database. Asked of every two names that are claimed in one namespace when a model is
    /// diffed, of EF Core's own objects too, and of the schemas and the tables the claims are
    /// scoped to.
    /// </summary>
    /// <remarks>
    /// <para>
    /// The answer is the database's rule and not .NET's: PostgreSQL compares a delimited name code
    /// point by code point, SQLite folds the letters of ASCII, and SQL Server compares by the
    /// collation of the database, which a model does not state. Where the rule is not known
    /// offline the answer is <see cref="NameComparison.NotDecided" />, and never a guess: two
    /// names said to be two that the database takes for one are a migration that is refused when
    /// it is applied.
    /// </para>
    /// <para>
    /// A rule of the dialect's own, never a culture's comparison: that one moves with the runtime
    /// and the machine, and under invariant globalization it compares by case alone.
    /// </para>
    /// </remarks>
    /// <param name="first">One name.</param>
    /// <param name="second">The other.</param>
    NameComparison Compare(Identifier first, Identifier second);

    /// <summary>
    /// The namespace a claim's name is taken in, in the words of this database, as a finding
    /// names it: <c>the relations of schema 'public'</c>, <c>the indexes of table 'dbo.Orders'</c>.
    /// </summary>
    /// <param name="claim">The claim.</param>
    string Describe(NameClaim claim);

    /// <summary>
    /// What an operation of EF Core's does to the database: the changes it stands for, that the
    /// provider writes nothing for it, or that nobody knows. The planner asks it of every
    /// operation of a migration, in their order, when a model declares an object.
    /// </summary>
    /// <remarks>
    /// What the provider's generator writes decides, not what the operation is called: an alter
    /// written as a drop and an add is a dropped column. A dialect overrides this for what its
    /// provider does otherwise than <see cref="SchemaDialect" /> says, and answers for its
    /// provider's own operation types, and it holds each such rule against the generator in a test.
    /// </remarks>
    /// <param name="operation">The operation.</param>
    OperationEffect EffectOf(Microsoft.EntityFrameworkCore.Migrations.Operations.MigrationOperation operation);

    /// <summary>
    /// Writes what the provider's generator leaves out of an operation, so that the operation does
    /// what <see cref="EffectOf" /> says of it. The planner puts it right behind the operation, and
    /// asks for it where a declared object is on one of the operation's tables or needs one of its
    /// objects: what the provider does with a table nothing is declared on stays the provider's.
    /// </summary>
    /// <remarks>
    /// The statement stands in migrations, where it is applied by later versions of the provider
    /// too. So it has to do nothing, and not fail, once the provider writes it as well. A dialect
    /// holds against the generator that it still leaves it out, as it does each rule of
    /// <see cref="EffectOf" />.
    /// </remarks>
    /// <param name="operation">The operation, which names its table as the database has it when it runs.</param>
    /// <param name="sql">Where the statement goes, if there is one.</param>
    void Complete(Microsoft.EntityFrameworkCore.Migrations.Operations.MigrationOperation operation, SchemaSql sql);

    /// <summary>
    /// Why a migration applied in this way cannot hold a statement that runs outside a
    /// transaction, or null when it can. The answer is a sentence of the provider's package that
    /// ends with the way out, since only that package knows it.
    /// </summary>
    /// <remarks>
    /// Asked when the SQL of a migration is generated, of a statement written with
    /// <c>suppressTransaction: true</c>. Such a statement is refused with the answer, and the
    /// object it is for named, and nothing is written. The migration itself is not at fault: the
    /// same one is applied by a bundle and written into a script.
    /// </remarks>
    /// <param name="options">How the migration is applied: as a script, an idempotent one, or by commands.</param>
    string? WhyNotOutsideTransaction(Microsoft.EntityFrameworkCore.Migrations.MigrationsSqlGenerationOptions options);

    /// <summary>
    /// The schema the database puts an object in when its statement names none, or null when the
    /// dialect does not know it. A name claimed by a table without a schema is compared under it
    /// with one in that schema.
    /// </summary>
    /// <remarks>
    /// A model's own default schema is in the relational model already: a table without a schema
    /// is in the model's default schema when the model sets one, and only otherwise in this one.
    /// The answer is the database's as it is created, not as a session may be set up: where
    /// PostgreSQL's <c>search_path</c> points elsewhere, the database is one the model does not
    /// describe, and its tables are not where the model says they are.
    /// </remarks>
    Identifier? DefaultSchema { get; }
}

/// <summary>
/// A member of a JSON document, as the model has it: what <see cref="ISchemaDialect.JsonMember" />
/// writes an expression for.
/// </summary>
/// <param name="Container">The column that holds the document.</param>
/// <param name="Path">
/// The names from the document down to the member, as the JSON has them
/// (<c>HasJsonPropertyName</c>, or the property's name). At least one.
/// </param>
/// <param name="Kind">What the member is.</param>
/// <param name="StoreType">
/// The member's store type as the model's mapping states it, for a scalar; the document's own
/// type for a nested document or a collection.
/// </param>
/// <param name="Mapping">The member's type mapping, for a scalar or a collection of scalars; null for a nested document.</param>
[Experimental(SchemaKitDiagnosticIds.ContributorContract)]
public sealed record JsonMember(
    Identifier Container,
    ValueList<string> Path,
    JsonMemberKind Kind,
    string StoreType,
    RelationalTypeMapping? Mapping);

/// <summary>What a member of a JSON document is.</summary>
[Experimental(SchemaKitDiagnosticIds.ContributorContract)]
public enum JsonMemberKind
{
    /// <summary>One value: a number, a text, a flag.</summary>
    Scalar,

    /// <summary>An array: a collection of scalars, or of documents.</summary>
    Collection,

    /// <summary>A document inside the document.</summary>
    Document,
}

/// <summary>A name something of the provider's takes that the kernel has no word for: <see cref="ISchemaDialect.ProviderClaims" />.</summary>
/// <param name="Claim">The name and the namespace it is taken in, under a kind of the provider's package.</param>
/// <param name="Holder">
/// What takes it, as a finding names it: <c>the default constraint 'DF_Orders_Total' of 'Orders'</c>.
/// Two claims with one holder are two names of one object.
/// </param>
[Experimental(SchemaKitDiagnosticIds.ContributorContract)]
public sealed record ProviderNameClaim(NameClaim Claim, string Holder);

/// <summary>The objects of a model that EF Core creates itself and that take a name.</summary>
[Experimental(SchemaKitDiagnosticIds.ContributorContract)]
public enum SchemaModelObject
{
    /// <summary>A table.</summary>
    Table,

    /// <summary>An index declared with <c>HasIndex</c>.</summary>
    Index,

    /// <summary>A primary key.</summary>
    PrimaryKey,

    /// <summary>A unique constraint: an alternate key.</summary>
    UniqueConstraint,

    /// <summary>A foreign key.</summary>
    ForeignKey,

    /// <summary>A check constraint.</summary>
    CheckConstraint,

    /// <summary>A sequence.</summary>
    Sequence,
}

/// <summary>What a dialect says of two names: <see cref="ISchemaDialect.Compare" />.</summary>
[Experimental(SchemaKitDiagnosticIds.ContributorContract)]
public enum NameComparison
{
    /// <summary>The database takes the two for one name: claimed in one namespace, they collide.</summary>
    OneName,

    /// <summary>The database keeps the two apart, however it is set up.</summary>
    /// <remarks>
    /// An answer is as good as the rule behind it. The kernel's own dialect, and SQL Server's with
    /// it, read two names a character at a time, which cannot see what a collation makes of a
    /// sequence of letters: a contraction, as Hungarian's <c>ccs</c> read as <c>cscs</c>, or an
    /// expansion, as <c>ä</c> read as <c>ae</c> by a German phone-book collation. Such a pair is
    /// answered with this, and a database under that collation refuses the second name when the
    /// migration is applied (SQL Server's Msg 1913): with an error, and with nothing replaced.
    /// </remarks>
    TwoNames,

    /// <summary>
    /// Not decided without the database: it takes the two for one name or for two by a rule the
    /// model does not state, such as a collation. Claimed in one namespace, the two are refused
    /// as names that may be one.
    /// </summary>
    NotDecided,
}

/// <summary>What <see cref="SchemaDialect" /> is built from. A record, so adding a member breaks no derived dialect.</summary>
/// <param name="SqlGenerationHelper">The provider's own helper: SchemaKit delimits and terminates as the provider does.</param>
/// <param name="TypeMappingSource">The provider's type mappings, for literals.</param>
[Experimental(SchemaKitDiagnosticIds.ContributorContract)]
public sealed record SchemaDialectDependencies(
    ISqlGenerationHelper SqlGenerationHelper,
    IRelationalTypeMappingSource TypeMappingSource);

/// <summary>
/// The dialect of a provider SchemaKit has no package for, and the base of the ones it has: it asks
/// the provider's own services wherever they answer.
/// </summary>
/// <param name="dependencies">The provider's services.</param>
/// <param name="maxIdentifierLength">
/// The longest identifier the database keeps, as the model states it
/// (<c>Relational:MaxIdentifierLength</c>); zero for no limit.
/// </param>
[Experimental(SchemaKitDiagnosticIds.ContributorContract)]
public partial class SchemaDialect(SchemaDialectDependencies dependencies, int maxIdentifierLength = 0) : ISchemaDialect
{
    /// <summary>The provider's services.</summary>
    protected SchemaDialectDependencies Dependencies { get; } = dependencies;

    /// <summary>The longest identifier the database keeps, in the unit <see cref="Measure" /> counts; zero for no limit.</summary>
    protected virtual int MaxIdentifierLength { get; } = maxIdentifierLength;

    /// <summary>
    /// The length the database counts. Characters here; PostgreSQL counts bytes, so its dialect
    /// overrides this.
    /// </summary>
    protected virtual int Measure(string name) => name.Length;

    /// <inheritdoc />
    public virtual Identifier Identifier(string name)
    {
        ArgumentException.ThrowIfNullOrEmpty(name);
        if (MaxIdentifierLength > 0 && Measure(name) is var length && length > MaxIdentifierLength)
            return new Identifier(name, TooLong(name, length, MaxIdentifierLength, SchemaKitStrings.IdentifierTooLong(name, length, MaxIdentifierLength)));

        return new Identifier(name);
    }

    /// <summary>How long a name is as the database counts it, for the kernel's own use.</summary>
    internal int LengthOf(string name) => Measure(name);

    /// <summary>
    /// The finding against a name that is longer than the database keeps (<c>SK1010</c>), for a
    /// dialect that measures more names than an identifier. What uses the name is filled in where
    /// the finding is made of a model.
    /// </summary>
    /// <param name="name">The name.</param>
    /// <param name="length">Its length, in the unit the limit is in.</param>
    /// <param name="limit">What the database keeps.</param>
    /// <param name="text">What the finding says of it, with what the database would do.</param>
    protected static SchemaDiagnostic TooLong(string name, int length, int limit, string text)
    {
        ArgumentException.ThrowIfNullOrEmpty(name);
        ArgumentException.ThrowIfNullOrEmpty(text);
        return new SchemaDiagnostic.NameTooLong(name, length, limit, [], text);
    }

    /// <summary>The same name with a finding against it.</summary>
    /// <param name="name">A name this dialect made.</param>
    /// <param name="finding">What is to say against it in the context's own model.</param>
    protected static SqlName WithFinding(SqlName name, SchemaDiagnostic finding)
    {
        ArgumentNullException.ThrowIfNull(name);
        ArgumentNullException.ThrowIfNull(finding);
        return new SqlName(name.Name, name.IsBare, finding);
    }

    /// <inheritdoc />
    /// <remarks>A name that is delimited (<see cref="DelimitedName" />), in any case and whatever it holds.</remarks>
    public virtual SqlName Name(string name) => DelimitedName(name);

    /// <inheritdoc />
    /// <remarks>
    /// What <see cref="Name" /> makes of it, here: EF Core Relational's own generator writes a
    /// column's collation as the provider delimits an identifier, and so do SQLite's and
    /// Npgsql's. A provider whose generator writes it otherwise says so in its dialect, as SQL
    /// Server's does with a bare name (<see cref="BareName" />), and holds the rule against the
    /// generator in a test.
    /// </remarks>
    public virtual SqlName Collation(string name) => Name(name);

    /// <summary>
    /// A name that is written as the provider delimits an identifier, by
    /// <see cref="Delimit(SqlName)" />. It may hold anything: the delimiters are what keeps it a
    /// name.
    /// </summary>
    /// <param name="name">The name, as the database has it.</param>
    protected SqlName DelimitedName(string name)
    {
        ArgumentException.ThrowIfNullOrEmpty(name);
        return new SqlName(name, isBare: false);
    }

    /// <summary>
    /// A name that is written as it is, for where the database takes no delimiters. Held to
    /// ASCII letters, digits and underscores, the first no digit, and refused otherwise: nothing
    /// stands between a bare name and the statement, so it must not be able to carry anything
    /// but a word into one. Only a dialect can call this, which is what keeps a bare name from
    /// being a hole for a string.
    /// </summary>
    /// <param name="name">The name, as the database has it.</param>
    protected SqlName BareName(string name)
    {
        ArgumentException.ThrowIfNullOrEmpty(name);
        if (!BareNameForm().IsMatch(name))
            throw new InvalidOperationException(SchemaKitStrings.NotABareName(name));

        return new SqlName(name, isBare: true);
    }

    /// <inheritdoc />
    /// <remarks>
    /// The grammar is PostgreSQL's, the widest of the providers': one to 63 of
    /// <c>+ - * / &lt; &gt; = ~ ! @ # % ^ &amp; | ` ?</c>, with no comment start in it.
    /// </remarks>
    public virtual SqlOperator Operator(string token)
    {
        ArgumentException.ThrowIfNullOrEmpty(token);
        if (!OperatorToken().IsMatch(token) || token.Contains("--", StringComparison.Ordinal) || token.Contains("/*", StringComparison.Ordinal))
            throw new ArgumentException(SchemaKitStrings.NotAnOperator(token), nameof(token));

        return new SqlOperator(token);
    }

    /// <inheritdoc />
    public virtual SqlFragment Literal(string value)
    {
        ArgumentNullException.ThrowIfNull(value);
        var mapping = Dependencies.TypeMappingSource.FindMapping(typeof(string))
                      ?? throw new InvalidOperationException(SchemaKitStrings.NoStringMapping);
        return new SqlFragment(mapping.GenerateSqlLiteral(value));
    }

    /// <inheritdoc />
    /// <remarks>Through the provider's mapping of a string of that kind, as the plain literal is.</remarks>
    public virtual SqlFragment Literal(string value, bool unicode)
    {
        ArgumentNullException.ThrowIfNull(value);
        var mapping = Dependencies.TypeMappingSource.FindMapping(typeof(string), storeTypeName: null, unicode: unicode)
                      ?? throw new InvalidOperationException(SchemaKitStrings.NoStringMapping);
        return new SqlFragment(mapping.GenerateSqlLiteral(value));
    }

    /// <inheritdoc />
    /// <remarks>
    /// Refused here, as an idempotent script is for a statement outside a transaction: how a
    /// database reads a string constant, and whether it runs a statement from one, is a fact about
    /// that database, and nobody has said it of a provider without a package. A provider's dialect
    /// that knows says so, and holds its answer against the server. <see cref="Literal(string)" />
    /// is no answer: it writes a value as the provider's queries write one, which SQL Server's
    /// <c>EXEC</c> refuses for a text with a line break (Msg 102).
    /// </remarks>
    public virtual string StatementConstant(string statement)
    {
        ArgumentNullException.ThrowIfNull(statement);
        throw new InvalidOperationException(SchemaKitStrings.NoStatementConstant);
    }

    /// <inheritdoc />
    public virtual SchemaDiagnostic? AgainstAConstant(string statement) => null;

    /// <inheritdoc />
    /// <remarks>As it is: how a database says a text otherwise is its package's to know.</remarks>
    public virtual string Carried(string statement) => statement;

    /// <inheritdoc />
    public virtual string Delimit(Identifier identifier)
    {
        ArgumentNullException.ThrowIfNull(identifier);
        return Dependencies.SqlGenerationHelper.DelimitIdentifier(identifier.Name);
    }

    /// <inheritdoc />
    /// <remarks>
    /// A bare name as it is, which was checked where it was made, and every other name through
    /// the provider's helper, as an identifier is. No database's reserved words are known here
    /// and none has to be: a delimited name is delimited whatever it is. A provider whose
    /// helper leaves a name bare that its server reserves, or whose statements were always
    /// written otherwise, overrides this, as PostgreSQL's dialect does (issue 284).
    /// </remarks>
    public virtual string Delimit(SqlName name)
    {
        ArgumentNullException.ThrowIfNull(name);
        return name.IsBare ? name.Name : Dependencies.SqlGenerationHelper.DelimitIdentifier(name.Name);
    }

    /// <inheritdoc />
    /// <remarks>
    /// The form a store type has on the providers known here: words, with one list of numbers,
    /// or <c>max</c>, in parentheses, and one pair of brackets behind it for an array. A name may have its
    /// schema in front, and either may stand in double quotes, with each quote inside doubled.
    /// Anything else is not written: there is no hole for a string, and a type's name is no
    /// exception to why.
    /// </remarks>
    public virtual SqlFragment TypeName(string storeType)
    {
        ArgumentException.ThrowIfNullOrEmpty(storeType);
        if (!StoreTypeForm().IsMatch(storeType))
            throw new InvalidOperationException(SchemaKitStrings.NotAStoreType(storeType));

        return new SqlFragment(storeType);
    }

    /// <inheritdoc />
    /// <remarks>
    /// Refused here: how a member is written is a provider's own, and one written otherwise than
    /// the provider's queries write it is an index no query uses.
    /// </remarks>
    public virtual SqlFragment JsonMember(JsonMember member, SchemaSql sql)
    {
        ArgumentNullException.ThrowIfNull(member);
        throw new InvalidOperationException(SchemaKitStrings.NoJsonMembers(member.Container.Name, string.Join(".", member.Path)));
    }

    /// <inheritdoc />
    public virtual string StatementTerminator => Dependencies.SqlGenerationHelper.StatementTerminator;

    /// <inheritdoc />
    /// <remarks>
    /// A sequence the model has and a schema something of the model is in, a table, a view or a
    /// sequence, come from the model, and so does the schema a stock database has
    /// (<see cref="DefaultSchema" />). Names are compared as they are written. Every other kind is
    /// a provider's own, whose package's dialect answers for it.
    /// </remarks>
    public virtual BaseObjectSource SourceOf(BaseObject needed, IRelationalModel model)
    {
        ArgumentNullException.ThrowIfNull(needed);
        ArgumentNullException.ThrowIfNull(model);

        if (ReferenceEquals(needed.Kind, BaseObjectKinds.Sequence) && needed.In(DefaultSchemas.Of(model.Model, this)).Scope is SchemaScope.Schema scope)
            return From(model.Sequences.Any(sequence => sequence.Name == needed.Name.Name && (sequence.Schema ?? DefaultSchema?.Name) == scope.Name?.Name));

        if (ReferenceEquals(needed.Kind, BaseObjectKinds.Schema) && needed.Scope is SchemaScope.Database)
            return From(model.Tables.Select(table => table.Schema)
                .Concat(model.Views.Select(view => view.Schema))
                .Concat(model.Sequences.Select(sequence => sequence.Schema))
                .Append(DefaultSchema?.Name)
                .Contains(needed.Name.Name));

        return BaseObjectSource.None;

        static BaseObjectSource From(bool model) => model ? BaseObjectSource.Model : BaseObjectSource.None;
    }

    /// <inheritdoc />
    /// <remarks>
    /// Refused here, as this dialect answers <see cref="BaseObjectSource.Ensured" /> for nothing:
    /// what installs an extension is a provider's own statement, and an object whose dependency
    /// nothing satisfies must not be created as if something had.
    /// </remarks>
    public virtual void Ensure(BaseObject needed, IReadOnlyModel model, SchemaSql sql)
    {
        ArgumentNullException.ThrowIfNull(needed);
        throw new InvalidOperationException(SchemaKitStrings.NothingEnsures(needed));
    }

    /// <summary>
    /// The scopes most databases share: a table and a sequence are named within their schema, an
    /// index within its table, a constraint within its table, under the kinds of
    /// <see cref="DefaultNameKinds" />. A provider whose rule differs overrides this, with kinds
    /// of its own; PostgreSQL's index is a relation of the schema, and SQL Server's constraint an
    /// object of it.
    /// </summary>
    public virtual IEnumerable<NameClaim> Claims(SchemaModelObject kind, TableRef table, Identifier name)
    {
        ArgumentNullException.ThrowIfNull(table);
        ArgumentNullException.ThrowIfNull(name);

        return kind switch
        {
            SchemaModelObject.Table or SchemaModelObject.Sequence => [new NameClaim(DefaultNameKinds.Relation, new SchemaScope.Schema(table.Schema), name)],
            SchemaModelObject.Index                               => [new NameClaim(DefaultNameKinds.Index, new SchemaScope.Table(table), name)],
            _                                                     => [new NameClaim(DefaultNameKinds.Constraint, new SchemaScope.Table(table), name)],
        };
    }

    /// <inheritdoc />
    /// <remarks>None here: what a provider's model has beyond EF Core Relational's is its package's to say.</remarks>
    public virtual IEnumerable<ProviderNameClaim> ProviderClaims(IRelationalModel model) => [];

    /// <inheritdoc />
    /// <remarks>
    /// <para>
    /// The strictest reading, for a provider nobody measured: two names that are equal code unit
    /// by code unit are one, two that still differ once everything a collation may pass over is
    /// off them are two, and the rest is not decided. What is passed over is trailing blanks,
    /// case, accents, the width of a character and the kana type, by a table of this assembly's
    /// own (<c>Sql/Tables/NameFold.txt</c>): the Latin, Greek, Cyrillic and Armenian letters, the
    /// two kana and the half-width and full-width forms. And two characters nobody sees, as SQL
    /// Server was measured to take them: a soft hyphen is passed over, and an ideographic space
    /// is a blank, inside a name and at its end. A character the table does not have is compared
    /// as it is.
    /// </para>
    /// <para>
    /// The limit of a reading that goes a character at a time: it cannot see a collation's
    /// contractions and expansions, where a sequence of letters is read as another. Hungarian's
    /// <c>ccs</c> and <c>cscs</c>, and <c>ä</c> and <c>ae</c> under a German phone-book
    /// collation, are one name to SQL Server under those collations and two names here. The
    /// server then refuses the second when the migration is applied (Msg 1913), with an error
    /// and with nothing replaced.
    /// </para>
    /// <para>
    /// A provider's dialect overrides this with its database's rule, and holds it against the
    /// database: PostgreSQL's decides every pair by code point.
    /// </para>
    /// </remarks>
    public virtual NameComparison Compare(Identifier first, Identifier second)
    {
        ArgumentNullException.ThrowIfNull(first);
        ArgumentNullException.ThrowIfNull(second);

        if (string.Equals(first.Name, second.Name, StringComparison.Ordinal)) return NameComparison.OneName;
        return NameFold.Differ(first.Name, second.Name) ? NameComparison.TwoNames : NameComparison.NotDecided;
    }

    /// <inheritdoc />
    /// <remarks>
    /// The kind's own words and the scope: <c>the indexes of table 'app.things'</c>,
    /// <c>the tables and sequences of the default schema</c>. A provider's dialect overrides this
    /// for a kind it has more to say of, such as what else is in the namespace.
    /// </remarks>
    public virtual string Describe(NameClaim claim)
    {
        ArgumentNullException.ThrowIfNull(claim);
        return $"the {claim.Kind.Names} of {Describe(claim.Scope)}";
    }

    /// <summary>A scope in words: <c>table 'app.things'</c>, <c>schema 'app'</c>, <c>the default schema</c>, <c>the database</c>.</summary>
    /// <param name="scope">The scope.</param>
    protected static string Describe(SchemaScope scope)
    {
        ArgumentNullException.ThrowIfNull(scope);
        return scope switch
        {
            SchemaScope.Table table                   => $"table '{table.Ref}'",
            SchemaScope.Schema { Name: { } schema }   => $"schema '{schema.Name}'",
            SchemaScope.Schema                        => "the default schema",
            SchemaScope.Database                      => "the database",
        };
    }

    /// <inheritdoc />
    /// <remarks>
    /// Null here: which schema a provider without a package puts an unqualified table in is not
    /// the kernel's to guess. A table without a schema then shares a namespace only with another
    /// table without one.
    /// </remarks>
    public virtual Identifier? DefaultSchema => null;

    /// <inheritdoc />
    /// <remarks>
    /// An idempotent script is refused here: whether a provider carries such a statement in one
    /// is a fact about its generator and its database, and nobody has said it of a provider
    /// without a package. PostgreSQL does not (the statement is lost, and the migration recorded,
    /// spike D), SQL Server does. A provider's dialect that knows says so; until then what is not
    /// known is not written. A plain script and the migrator's commands run the statement by
    /// itself, outside a transaction, which is what it asked for.
    /// </remarks>
    public virtual string? WhyNotOutsideTransaction(Microsoft.EntityFrameworkCore.Migrations.MigrationsSqlGenerationOptions options)
        => options.HasFlag(Microsoft.EntityFrameworkCore.Migrations.MigrationsSqlGenerationOptions.Idempotent)
            ? SchemaKitStrings.NotKnownToCarry
            : null;

    /// <inheritdoc />
    /// <remarks>
    /// EF Core Relational's own operations, and no provider's: what a provider's generator
    /// writes otherwise, and its own operation types, are its package's dialect's to say
    /// (issue 116). SQLite's rebuild of a table is not said here either: the planner adds it,
    /// until SQLite has a dialect to say it. One answer is a reading and no fact of EF Core
    /// Relational's: an alter that changes a column's computation, or whether a computed column
    /// is stored, is a dropped column. A provider nobody measured may alter such a column in
    /// place; said as dropped, a migration fails or rebuilds an object that did not need it,
    /// where said as altered an object could be gone without an error.
    /// </remarks>
    public virtual OperationEffect EffectOf(Microsoft.EntityFrameworkCore.Migrations.Operations.MigrationOperation operation)
    {
        ArgumentNullException.ThrowIfNull(operation);
        return Migrations.Internal.BaseChanges.EffectOf(operation, this);
    }

    /// <inheritdoc />
    /// <remarks>
    /// Nothing here: what a generator leaves out is known of a provider that was measured, and its
    /// package's dialect says it.
    /// </remarks>
    public virtual void Complete(Microsoft.EntityFrameworkCore.Migrations.Operations.MigrationOperation operation, SchemaSql sql)
    {
        ArgumentNullException.ThrowIfNull(operation);
        ArgumentNullException.ThrowIfNull(sql);
    }

    /// <summary>A table as an operation names it: a schema that is null is the default one.</summary>
    /// <param name="schema">The schema, or null.</param>
    /// <param name="name">The table.</param>
    protected TableRef TableOf(string? schema, string name) => new(schema is null ? null : Identifier(schema), Identifier(name));

    // To the end of the text, \z: a dollar sign also matches ahead of a line break that ends it.
    [GeneratedRegex(@"\A[A-Za-z_][A-Za-z0-9_]*\z", RegexOptions.CultureInvariant)]
    private static partial Regex BareNameForm();

    // To the end of the text too (issue 401): with a dollar sign, `integer\n` was a store type.
    // A type of a schema, and a name in double quotes with each quote in it doubled: 5.x and the
    // provider's queries write them as the model states them (issue 545). What a pair of quotes
    // holds ends with them, and no control character or line's end is among it.
    [GeneratedRegex(
        @"\A(?:(?:[A-Za-z_][A-Za-z0-9_]*|""(?:[^""\p{Cc}\u2028\u2029]|"""")+"")\.)?(?:""(?:[^""\p{Cc}\u2028\u2029]|"""")+""|[A-Za-z_][A-Za-z0-9_]*(?: [A-Za-z_][A-Za-z0-9_]*)*)"
        + @"(?:\((?:\d+(?:, ?\d+)?|max)\))?(?: [A-Za-z_][A-Za-z0-9_]*)*(?:\[\])?\z", RegexOptions.CultureInvariant)]
    private static partial Regex StoreTypeForm();

    // And here (issue 401): with a dollar sign, `&&\n` was an operator, and another one than `&&`.
    [GeneratedRegex(@"\A[+\-*/<>=~!@#%^&|`?]{1,63}\z")]
    private static partial Regex OperatorToken();
}
