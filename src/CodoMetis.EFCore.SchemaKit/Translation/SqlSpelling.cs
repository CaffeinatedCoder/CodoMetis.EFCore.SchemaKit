using System.Diagnostics.CodeAnalysis;
using System.Reflection;
using Microsoft.EntityFrameworkCore.Metadata;

namespace CodoMetis.EFCore.SchemaKit;

/// <summary>
/// An argument of a call in a lambda, as a <see cref="SqlSpelling" /> is handed it.
/// </summary>
/// <param name="Sql">The argument as SQL, with each column as <c>{Path}</c>.</param>
/// <param name="IsValue">Whether the argument reads nothing from the entity, so that its value is known where the lambda is written.</param>
/// <param name="Value">The value, when <paramref name="IsValue" /> is true. It can be null.</param>
[Experimental(SchemaKitDiagnosticIds.ContributorContract)]
public readonly record struct SpelledArgument(string Sql, bool IsValue, object? Value);

/// <summary>
/// An operand of a <c>??</c> or of a string concatenation, as a <see cref="SqlSpelling" /> is handed it.
/// </summary>
/// <param name="Sql">The operand as SQL, with each column as <c>{Path}</c>.</param>
/// <param name="Type">
/// The C# type of what <paramref name="Sql" /> is, without its <c>Nullable&lt;T&gt;</c>. An <c>int</c>
/// column the lambda widens to a <c>long</c> is a <c>long</c> where the SQL casts it, and an
/// <c>int</c> beside a <c>long</c> column, where it does not. A string the lambda converts to <c>object</c>
/// is a string, but for one in a column with a store type of its own, which the providers' queries
/// cast to text there as they cast a number: its type is <c>object</c>.
/// </param>
/// <param name="CanBeNull">Whether the operand can be null.</param>
/// <param name="HasDefaultStoreType">
/// Whether the operand is stored as the provider stores its C# type where a model says nothing: false
/// for a column with a length, a precision or a type of its own or with a converter, for what is
/// computed from such columns alone, and for SQL written by hand, of which nobody knows it. True for
/// a value, which takes the type of what it stands beside, and for every operand where the lambda is
/// written, since only the model says it and nothing is stored there. A database whose function
/// takes the type of its first operand, as SQL Server's <c>ISNULL</c> does, needs this: it cuts a
/// longer second operand off.
/// </param>
/// <param name="StoreType">
/// The store type of the operand as the model has it, <c>jsonb</c> or <c>varchar(10)</c>, where the operand is a
/// column, or a <c>??</c> whose columns all have that one. Null for anything else, whose type the database works
/// out or only SQL written by hand knows: a value, what a function or a concatenation makes, a cast. A member of
/// a JSON document is among them: its type is that of the SQL the dialect reads it by, <c>-&gt;&gt;</c> or
/// <c>JSON_VALUE</c>, and not the one the model states, which <paramref name="MemberStoreType" /> is. Null too where the lambda is written. A <see cref="string" /> says what
/// C# reads and not what the database holds: PostgreSQL joins no two of an integer and a <c>jsonb</c>, and a
/// spelling that has to tell a text from what is none there asks this.
/// </param>
/// <param name="IsValue">
/// Whether the operand reads nothing from the entity, so that <paramref name="Sql" /> is a literal the spelling
/// wrote. A literal has no type of its own on some databases: PostgreSQL reads one beside a <c>jsonb</c> as JSON.
/// </param>
/// <param name="MemberStoreType">
/// The store type the model has for a member of a JSON document, of a <c>??</c> that of the first member in it. Null for
/// anything else, and where the lambda is written. It says what is stated and not what the SQL is: the provider's
/// dialect reads most members as a text whatever they state, and PostgreSQL's one stated <c>json</c> as JSON, with the
/// quotes JSON has around a text. A spelling whose dialect does so says it with <see cref="SqlSpelling.JoinedAsNoText" />.
/// </param>
/// <param name="IsCastInTheQuery">
/// Of an operand of a concatenation in a key, whether EF Core's query makes a text of it by a cast: what C# boxes, a number or a
/// <c>Guid</c>, and what the lambda converts to <c>object</c> itself, <c>(object)x.Doc</c> or <c>(object)"1"</c>, but for a string stored as the
/// provider stores one, which the query has as it is. Not beside a class the lambda does not convert, a <c>byte[]</c>, whose type the query
/// casts to instead. A key is there for the query, so a spelling that leaves such a cast out has to write it where its database would
/// join the operand otherwise without it. False in a condition, which answers as C# does, in a <c>??</c>, and in a whole key that converts
/// two joined as one, <c>(object)(x.Doc + x.Doc) + "1"</c>, which the query casts as one: no operand here is the two.
/// </param>
/// <param name="IsCoalescedInTheQuery">
/// Of an operand of a concatenation in a key that can be null, whether EF Core's query puts the empty text in place of its null. It does so where
/// the lambda joins the operand to a text, and not beside a class the lambda does not convert, a <c>byte[]</c>, whose type EF Core gives the
/// whole. False in a condition and in a <c>??</c>.
/// </param>
/// <param name="Group">
/// Of an operand <see cref="SqlSpelling.ConcatenationWithGroups" /> is handed that is a group of the lambda's, the operands in it; null for any other.
/// The <paramref name="Sql" /> is what the spelling writes for these without the empty text for a null the query does not have it for, its type is
/// <see cref="string" />, and it can be null.
/// </param>
[Experimental(SchemaKitDiagnosticIds.ContributorContract)]
public readonly record struct SpelledOperand(string Sql, Type Type, bool CanBeNull, bool HasDefaultStoreType, string? StoreType = null, bool IsValue = false, string? MemberStoreType = null, bool IsCastInTheQuery = false, bool IsCoalescedInTheQuery = false, IReadOnlyList<SpelledOperand>? Group = null);

/// <summary>Writes a call from its target and its arguments, each already SQL.</summary>
/// <param name="target">What the method is called on, as SQL, with each column as <c>{Path}</c>.</param>
/// <param name="arguments">The arguments, in the method's order.</param>
[Experimental(SchemaKitDiagnosticIds.ContributorContract)]
public delegate string SpelledCall(string target, IReadOnlyList<SpelledArgument> arguments);

/// <summary>
/// How one provider's queries spell what a lambda holds: its functions, its literals, and the few
/// forms that are not the same SQL on every database. A lambda is translated for one provider,
/// never for all of them: an index serves a query only when its expression is written as that
/// provider's query writes it.
/// </summary>
/// <remarks>
/// <para>
/// A provider's package derives its spelling from this class and passes it to
/// <see cref="KeyTarget.Of" /> and <see cref="Predicate.Of{TEntity}" />. A consumer never does: it
/// writes a lambda into the provider's own factory, which knows whose it is. That is why the two
/// methods carry the contract's mark and the values they return do not. The kernel holds no
/// spelling: a provider without one has no value to pass, so a lambda cannot be stored for it as
/// another provider's SQL.
/// </para>
/// <para>
/// A package marks each parameter of its own API through which a consumer's lambda reaches
/// <see cref="KeyTarget.Of" /> or <see cref="Predicate.Of{TEntity}" /> for the kernel's analyzer,
/// which then reports what the translator refuses where the lambda is compiled, and not only
/// where it runs (<c>SK2001</c> to <c>SK2011</c>, <c>SK2017</c> to <c>SK2019</c>). The marker is an attribute of the package's
/// own, internal and in any namespace, named <c>DeclarationLambdaAttribute</c>, whose one
/// constructor argument is a string: the <see cref="Provider" /> of the spelling the lambda is
/// translated with, <c>[DeclarationLambda("PostgreSQL")]</c>. An attribute of that name in another
/// shape is no marker, and the analyzer passes its lambda over. A parameter over
/// <c>Expression&lt;Func&lt;TEntity, bool&gt;&gt;</c> is read as a condition, any other as a key.
/// The rules that read a spelling's tables are those of the spellings the kernel ships tables of,
/// the PostgreSQL and the SQL Server packages'; a lambda of another provider is held to the rest.
/// </para>
/// <para>
/// Where the parameter takes fewer lambdas than the translator takes, and the package refuses the
/// others where the lambda is written, the marker states the role of the parameter in a named
/// argument <c>Role</c>, a string, which its attribute has as a property:
/// <c>[DeclarationLambda("PostgreSQL", Role = "Path")]</c>. The analyzer knows two roles and
/// reports what each refuses where the lambda is compiled. <c>"Path"</c> is a parameter that
/// takes one property and nothing else, as <see cref="KeyTarget.Of" /> makes a
/// <see cref="KeyTarget.Column" /> of it (<c>SK2012</c>). <c>"SqlServerFilter"</c> is the
/// condition of a filtered index of SQL Server, in the forms SQL Server takes there: a property
/// compared with a value, the property first, a test for null, and those joined by <c>&amp;&amp;</c>
/// (<c>SK2013</c> to <c>SK2016</c>). A marker without a role holds a lambda to what the translator
/// takes, as before, and a role the analyzer does not know has no rule.
/// </para>
/// <para>
/// The kernel walks the lambda and keeps what is C#'s: which conversions keep a value, where a
/// comparison can be null and how that is compensated, the comparison and boolean operators,
/// which are the same on every database, and what a query leaves out of a lambda: a <c>??</c>
/// behind an operand that cannot be null, the null rows of a comparison behind a null test of its
/// column. Everything it writes besides those it asks of the spelling. SQL goes in and out as text in which a column is <c>{Path}</c>, the grammar of
/// <see cref="SqlTemplate.FromPlaceholders" />.
/// </para>
/// <para>
/// Three things the kernel takes for granted of every spelling. What <see cref="Methods" /> and
/// <see cref="Members" /> write is null exactly when one of its inputs is: the null compensation
/// tests the inputs' columns, as EF Core does. What <see cref="Concatenation(string, string)" /> writes from the
/// operands <see cref="ConcatenationOperand" /> wrote is never null. And one spelling is one
/// object: two lambdas are the same declaration only when their spellings are the same instance.
/// </para>
/// <para>
/// A literal has one writer for each place it stands in (#343). The spelling writes a value that
/// stands beside no column, <see cref="Literal" />: in a <c>??</c> fallback, as an argument. Two
/// types are the exception, a <c>decimal</c> and a <c>ulong</c>, which the provider's mapping of the
/// type writes there when the model is finalized, as its queries do: <c>5.0</c>, where a spelling
/// may have <c>5</c> (#548). The property's mapping writes a value compared with a column, when
/// the model is finalized, as the column stores it. <see cref="ColumnLiteral" /> has the last word on
/// either wherever a column says a store type. The dialect writes a literal of DDL, <c>ISchemaDialect.Literal</c>, such as a
/// JSON path, and chooses the provider's Unicode or non-Unicode string type for it. A package
/// keeps its spelling's string literal the dialect's Unicode one: the PostgreSQL package's test
/// <c>A_string_is_one_literal_to_the_spelling_and_to_the_dialect</c> holds it there.
/// </para>
/// </remarks>
[Experimental(SchemaKitDiagnosticIds.ContributorContract)]
public abstract class SqlSpelling
{
    /// <summary>A spelling of this provider's queries.</summary>
    /// <param name="provider">The provider, for a message.</param>
    protected SqlSpelling(string provider)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(provider);
        Provider = provider;
    }

    /// <summary>
    /// The provider whose queries are spelled this way, for a message, and the argument of the
    /// analyzer's marker on a parameter that takes a lambda for this spelling.
    /// </summary>
    public string Provider { get; }

    /// <summary>
    /// The methods a lambda may call on what it reads from the entity, by exact overload. A method
    /// that is not here is refused where the lambda is written.
    /// </summary>
    public abstract IReadOnlyDictionary<MethodInfo, SpelledCall> Methods { get; }

    /// <summary>
    /// The members a lambda may read of a value, such as a string's length, each written from its
    /// target. <c>Nullable&lt;T&gt;.Value</c> and <c>HasValue</c> are the kernel's and need no entry.
    /// </summary>
    public abstract IReadOnlyDictionary<MemberInfo, Func<string, string>> Members { get; }

    /// <summary>
    /// The types of the values <see cref="Literal" /> writes without knowing the column they are
    /// compared with. A value of another type is written only where it is compared with a property,
    /// by that property's mapping, when the model is finalized.
    /// </summary>
    public abstract IReadOnlySet<Type> LiteralTypes { get; }

    /// <summary>A value of one of <see cref="LiteralTypes" /> as a literal. Null is the kernel's to write.</summary>
    /// <param name="value">The value, never null.</param>
    public abstract string Literal(object value);

    /// <summary>
    /// A value beside a column, as a literal of the column's type. The provider's mapping of the property or this
    /// spelling has written it as <paramref name="literal" />. A spelling writes another one where its database reads that
    /// one as another value or compares it with no such column, and returns <paramref name="literal" /> for everything
    /// else, which is what this does unless a spelling says otherwise.
    /// </summary>
    /// <remarks>
    /// <para>
    /// The mapping's literal is the one EF Core's query has, and an index serves a query only with the same
    /// one. So a literal that is right stays as it is, whatever else could be written for it. One
    /// that is another value to the database is in the query as well, which then asks for other rows
    /// than its lambda, and no index over the right ones serves it (#665).
    /// </para>
    /// <para>
    /// It is asked when the model is finalized, for a value compared with a property, which the mapping has written; for one
    /// compared with the member of a value object that is the whole column, which <see cref="Literal" /> has written
    /// where the value is of one of <see cref="LiteralTypes" />; and for the fallback of a <c>??</c>, and a value compared with a
    /// <c>??</c>, where all its columns have one store type and hold values of the literal's C# type. Not for a member
    /// of a JSON document, whose value in the document is the provider's text too. Not where no column says a type: for an argument, beside what a
    /// function makes. And not inside a concatenation of a key, whose text is EF Core's query's. A spelling refuses a
    /// value the column cannot hold with a <see cref="NotSupportedException" /> whose message is the reason and the way out:
    /// whoever builds the model gets one that names the entity type and the property ahead of it.
    /// </para>
    /// </remarks>
    /// <param name="value">
    /// The value as the column stores it, behind the property's converter: of a value object the value its
    /// converter writes, of an array the array. Its type may be one a spelling does not know: a plugin's of the
    /// provider, or the consumer's enum where the provider maps it to an enum of the database.
    /// </param>
    /// <param name="storeType">The column's store type as the model has it: <c>interval</c>, <c>numeric(18,2)</c>, <c>time</c> where the model says that and not the database's longer name, and a domain's own name, which does not say what it is over.</param>
    /// <param name="literal">What the mapping wrote for the value, or <see cref="Literal" />, or for a <c>decimal</c> and a <c>ulong</c> behind a <c>??</c> the mapping of the type.</param>
    public virtual string ColumnLiteral(object value, string storeType, string literal) => literal;

    /// <summary>
    /// An operand of a string concatenation. C# concatenates null as an empty string, so an operand
    /// that can be null is written as one that cannot, the way the provider's queries write it.
    /// </summary>
    /// <param name="operand">The operand. One whose type is not <see cref="string" /> is cast to text on a database that joins texts alone.</param>
    public abstract string ConcatenationOperand(SpelledOperand operand);

    /// <summary>The concatenation of two strings.</summary>
    /// <remarks>
    /// The kernel joins the operands of a lambda's concatenation from left to right, whatever
    /// groups the lambda put them in: <c>a + (b + c)</c> is asked as <c>(a + b) + c</c> is, since
    /// the providers' queries write the two alike. So the left operand is one
    /// <see cref="ConcatenationOperand" /> wrote, or what this method wrote for the operands
    /// before, and the right operand is always one <see cref="ConcatenationOperand" /> wrote.
    /// </remarks>
    /// <param name="left">The left operand, or the concatenation of the operands before the right one.</param>
    /// <param name="right">The right operand.</param>
    public abstract string Concatenation(string left, string right);

    /// <summary>The concatenation of all operands of a lambda's, from left to right.</summary>
    /// <remarks>
    /// What the kernel asks. By default each operand is what <see cref="ConcatenationOperand" /> writes of it, joined
    /// by <see cref="Concatenation(string, string)" />, which is right where any two operands can be joined.
    /// The lambda's own groups are not in the list (<see cref="ConcatenationWithGroups" /> has the ones that count),
    /// and with them goes what C# promises of a group, that one side of each <c>+</c> is a text: of <c>x.TenantId + (x.Year + x.Number)</c> the first
    /// two operands are numbers. A database that joins no two numbers, as PostgreSQL, needs an
    /// override that makes a text of the first.
    /// </remarks>
    /// <param name="operands">The operands, two at least, as C# joins them.</param>
    public virtual string Concatenation(IReadOnlyList<SpelledOperand> operands)
        => operands.Select(ConcatenationOperand).Aggregate((left, right) => Concatenation(left, right));

    /// <summary>
    /// The concatenation of a key with a group in it that EF Core's query coalesces as one operand, or null for a key that is written by
    /// <see cref="Concatenation(IReadOnlyList{SpelledOperand})" />, which is what this says unless a spelling says otherwise.
    /// </summary>
    /// <remarks>
    /// <para>
    /// A group that has the type of a class is null where an operand of it is, and where the lambda joins it to a text the query has the empty text
    /// for the whole of it: on PostgreSQL <c>x.Code + (x.Blob + x.Nick)</c> is <c>"Code" || COALESCE("Blob" || "Nick", '')</c>. Joined from left to right it is
    /// another expression, with another value where <c>Nick</c> is null, and its index serves no such query. Asked when the model is finalized, ahead of the other
    /// for the whole key, and never of a condition. By then <see cref="Concatenation(IReadOnlyList{SpelledOperand})" /> was asked for the operands of each group, for the
    /// <see cref="SpelledOperand.Sql" /> of it, and told of one that can be null that it cannot, where the query has no empty text for it.
    /// </para>
    /// <para>
    /// Not asked of a key EF Core has no query for, one with SQL written by hand among them, and not of every key it has one for: not where two classes, or a class and
    /// a value, what C# boxes or what the lambda converts to <c>object</c>, are joined in a group, where a method or a <c>??</c> has two joined in it, where a dictionary stands in front of a group that
    /// joins a text to what has no type of its own, or where an operand begins with a value and reads the row behind it, <c>name ?? x.Nick</c> or
    /// <c>"v-{c}".Replace("{c}", x.Short)</c> over a column not stored as a string is by default. Those are asked of the other alone.
    /// </para>
    /// <para>
    /// How a query joins the two in the group is the provider's: SQLite's has a <c>+</c> there, which adds two numbers. And a database can reject the query
    /// for the types in it. A key is right as null for both.
    /// </para>
    /// </remarks>
    /// <param name="operands">The operands of the key, each such group one of them (<see cref="SpelledOperand.Group" />). Every other group is its operands, in the same row.</param>
    public virtual string? ConcatenationWithGroups(IReadOnlyList<SpelledOperand> operands) => null;

    /// <summary>
    /// The places of the operands of a concatenation that the database joins by an operator of their own type, and not as
    /// texts: PostgreSQL merges two <c>jsonb</c>. Beside them every other operand stored as such a type. And of the members
    /// of a JSON document it reads as JSON, whose text has quotes C# does not (<see cref="SpelledOperand.MemberStoreType" />).
    /// Empty where every operand is joined as C# joins it.
    /// </summary>
    /// <remarks>
    /// Asked of a condition, when its model is finalized. The condition would hold for other rows than its lambda, so
    /// the kernel refuses it with each of the operands and its store type named, and SQL written by hand as the way
    /// out, a cast for a column and a text read out of the document for a member: once they are texts, the condition has to be right. A key is not asked: it is there for EF Core's query, which
    /// has the same operator. By default empty, so a spelling that says nothing refuses nothing.
    /// </remarks>
    /// <param name="operands">The operands <see cref="Concatenation(IReadOnlyList{SpelledOperand})" /> is handed.</param>
    public virtual IReadOnlyList<int> JoinedAsNoText(IReadOnlyList<SpelledOperand> operands) => [];

    /// <summary>
    /// Why a key does not join these operands to a text, by what they are stored as; null where it is to be written, which is what
    /// this says unless a spelling says otherwise.
    /// </summary>
    /// <remarks>
    /// <para>
    /// Asked when the model is finalized, of each concatenation in a key, behind every rule for its operands and ahead of
    /// <see cref="IsMeasured" />. It is for a type whose operator beside a text makes something else than a text. A condition is not asked:
    /// it joins what <see cref="JoinedAsNoText" /> lets through.
    /// </para>
    /// <para>
    /// The answer is one or more whole sentences, for whoever builds the model. The kernel names the lambda ahead of it, and behind it
    /// <see cref="Sql.Unchecked{T}" />, which takes the key as EF Core's query has it, and SQL written by hand.
    /// </para>
    /// </remarks>
    /// <param name="operands">
    /// The operands <see cref="Concatenation(IReadOnlyList{SpelledOperand})" /> is handed, in their order, without the columns that stand in
    /// <see cref="Sql.Unchecked{T}" />. One alone where the others do. Where the answer is null for those, all of them: an answer then says that the
    /// key stands in the marker for it, and the kernel refuses one EF Core has no query for. A <c>??</c> whose columns have several store types, or that
    /// has SQL written by hand in it, is asked about by itself ahead of that, as one of the store type of each column, and keeps the first one there is an answer for.
    /// </param>
    public virtual string? WhyNotJoined(IReadOnlyList<SpelledOperand> operands) => null;

    /// <summary>
    /// Whether the package has measured what its database makes of a value, or of a second operand, beside a column of this
    /// store type and this C# type. True unless a spelling says otherwise, so a spelling that says nothing takes every
    /// column as before.
    /// </summary>
    /// <remarks>
    /// <para>
    /// Asked when the model is finalized, in a condition and in a key that is an expression, of each column that is compared, stands in a
    /// <c>??</c> or is joined in a concatenation, behind every other rule. A null test is not asked about, nor a key that is one property, nor
    /// what stands beside SQL written by hand, nor a member of a JSON document. Where the answer is false the kernel refuses
    /// the lambda with the property and both types named, and with the ways out: <see cref="Sql.Unchecked{T}" />, which takes
    /// the pair with the meaning of EF Core's query, and SQL written by hand.
    /// </para>
    /// <para>
    /// A package answers from a list it holds to a server, and says of a type it has not asked about that it has not: such a
    /// condition applies without an error where it means something else than the lambda.
    /// </para>
    /// </remarks>
    /// <param name="column">
    /// The column. Its <see cref="SpelledOperand.StoreType" /> is never null, and its <see cref="SpelledOperand.Type" /> is the C# type of the
    /// values in the column: the property's, and behind a converter that the model states or the type always has what that converter writes, a <c>string</c> for an
    /// enum stored as its name. Of a converter the provider chose for the store type alone it is the
    /// property's type: a <c>double</c> in a <c>real</c>.
    /// </param>
    public virtual bool IsMeasured(SpelledOperand column) => true;

    /// <summary>
    /// Why the order the database has for the values of an enum it has a type for may be another than C#'s, and what to do about it; null where it
    /// orders them alike, which is what this says unless a spelling says otherwise.
    /// </summary>
    /// <remarks>
    /// Asked when the model is finalized, for <c>&lt;</c>, <c>&gt;</c>, <c>&lt;=</c> and <c>&gt;=</c> over a column that holds an enum as
    /// itself, and neither as its number nor as its name. The answer is for the type and not for one model of it, since a model does not say
    /// which order a database that has the type already has. It is one or more whole sentences for whoever builds the model. The kernel names
    /// the lambda ahead of it, and <see cref="Sql.Unchecked{T}" /> behind it, which takes the comparison as it is.
    /// </remarks>
    /// <param name="storeType">The column's store type, the enum type as the model names it.</param>
    public virtual string? WhyNotOrdered(string storeType) => null;

    /// <summary>
    /// Why the database does not compare two operands as C# does, by what each is stored as; null where it
    /// does, which is what this says unless a spelling says otherwise.
    /// </summary>
    /// <remarks>
    /// <para>
    /// Asked when the model is finalized, of the two sides of a comparison and of each two operands of a
    /// <c>??</c>, in a condition and in a key, where both read the entity: a value beside a column is
    /// <see cref="ColumnLiteral" />'s. PostgreSQL's answers for a <c>timestamp with time zone</c> beside a <c>timestamp
    /// without time zone</c>, which it reads in the time zone of the session. What a spelling knows of an operand is
    /// its <see cref="SpelledOperand.StoreType" />, for a member of a JSON document its
    /// <see cref="SpelledOperand.MemberStoreType" />, and its C# type; both store types are null for what only the
    /// database works out, and such an operand is to be let through. A <c>??</c> whose columns all have one store type
    /// is asked about as a whole, and one over several by each of its columns, with whatever it is compared with.
    /// </para>
    /// <para>
    /// The answer is one or more whole sentences, the reason and the way out, for whoever builds the
    /// model. The kernel names the lambda ahead of it. <see cref="SpelledOperand.Sql" /> has each column as
    /// <c>{Path}</c>, as the consumer writes it into SQL of their own.
    /// </para>
    /// </remarks>
    /// <param name="left">The operand on the left, or the earlier one of a <c>??</c>.</param>
    /// <param name="right">The other.</param>
    /// <param name="others">
    /// What stands beside the two in the same comparison and in every <c>??</c> of it, what only the database can judge included. The
    /// answer is about the two. What it proposes has to be right with these as well: advice for two of three columns leaves the third.
    /// </param>
    public virtual string? WhyNotCompared(SpelledOperand left, SpelledOperand right, IReadOnlyList<SpelledOperand> others) => null;

    /// <summary>C#'s <c>a ?? b</c>, and a chain of it, <c>a ?? b ?? c</c>: the first of the operands that is not null.</summary>
    /// <remarks>
    /// The kernel hands over a chain as one list, whatever groups the lambda put it in:
    /// <c>(a ?? b) ?? c</c> and <c>a ?? (b ?? c)</c> are the operands <c>a</c>, <c>b</c>, <c>c</c>,
    /// since the providers' queries write one expression for either. What this writes is taken to
    /// be null exactly when every operand is: the null compensation tests each operand's columns.
    /// </remarks>
    /// <param name="operands">The operands in the order C# asks them. At least two.</param>
    public abstract string Coalesce(IReadOnlyList<SpelledOperand> operands);

    /// <summary>
    /// A boolean value where a condition stands, or its negation: a boolean column, or a literal.
    /// On a database whose boolean is a condition by itself, the value as it is; on one where it
    /// is a number, its comparison with what true or false is.
    /// </summary>
    /// <param name="value">The boolean column or literal as SQL.</param>
    /// <param name="negated">Whether the condition is that the value is false.</param>
    public abstract string Condition(string value, bool negated);

    /// <summary>
    /// A condition where a boolean value stands, the other way round of <see cref="Condition" />:
    /// the null test in <c>x.Open == x.Score.HasValue</c>. On a database whose boolean is a condition
    /// by itself, the condition in parentheses, which is what this writes unless a spelling says
    /// otherwise; on one where it is a number, the number for each case.
    /// </summary>
    /// <param name="condition">The condition as SQL, never null: <c>{Score} IS NOT NULL</c>.</param>
    public virtual string Value(string condition) => $"({condition})";

    /// <summary>
    /// The condition that holds where <paramref name="comparison" /> does not, a row for which it
    /// is null included: C#'s negation of a comparison with an operand that can be null.
    /// </summary>
    /// <param name="comparison">The comparison as SQL, such as <c>{Rank} &lt; 5</c>.</param>
    public abstract string UnlessTrue(string comparison);

    /// <summary>
    /// Whether a negation stays around what cannot be null, as <c>NOT (…)</c>: <c>!(x.Rank &gt; 1)</c>
    /// is then <c>NOT ({Rank} &gt; 1)</c>. When this is false the kernel writes the condition that
    /// holds instead, <c>{Rank} &lt;= 1</c>, as EF Core's queries do.
    /// </summary>
    /// <remarks>
    /// <para>
    /// True unless a spelling says otherwise. That is PostgreSQL's: its planner makes the one of
    /// the other before it compares an index with a query, and its stored conditions keep the
    /// <c>NOT</c> they were written with. SQL Server's says false: its queries hold the comparison
    /// that holds, and the filter of an index takes no <c>NOT</c> there.
    /// </para>
    /// <para>
    /// The kernel writes the complement itself, for every negation of the lambda: <c>&gt;</c> becomes
    /// <c>&lt;=</c>, <c>==</c> becomes <c>&lt;&gt;</c>, <c>IS NULL</c> becomes <c>IS NOT NULL</c>, an
    /// AND of conditions the OR of their complements, and two negations are none. A comparison that
    /// can be null by the model is written as it is whatever this says, with its null rows kept
    /// (<see cref="UnlessTrue" /> for an order), and so is a boolean by itself
    /// (<see cref="Condition" />). SQL written by hand has no complement anyone knows and keeps its
    /// <c>NOT</c>.
    /// </para>
    /// <para>
    /// What this says is in what a declaration stores: a spelling that changes its answer writes
    /// the conditions of such lambdas anew, and the next migration rebuilds their objects.
    /// </para>
    /// </remarks>
    public virtual bool KeepsNegation => true;

    /// <inheritdoc />
    public override string ToString() => Provider;
}
