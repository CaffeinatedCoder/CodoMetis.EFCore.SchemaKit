using CodoMetis.EFCore.SchemaKit.Infrastructure.Internal;

namespace CodoMetis.EFCore.SchemaKit;

/// <summary>What a declaration's lambda says beside C#: SQL written by hand, and a part of it that nobody has measured.</summary>
public static class Sql
{
    /// <summary>
    /// Stands for SQL written by hand in the lambda of a key, an element or a condition:
    /// <c>x => Sql.Raw&lt;string&gt;("lower({Email})")</c>,
    /// <c>where: x => Sql.Raw&lt;bool&gt;("{DeletedOn} IS NULL")</c>. It is read from the lambda
    /// and never called.
    /// </summary>
    /// <remarks>
    /// <para>
    /// <c>{Path}</c> outside a single-quoted literal stands for the column of that property path,
    /// and is the only way a column is known to be read. Everything else reaches the database as
    /// it is written: nothing checks it, and nothing delimits a name in it. The object it is part
    /// of is taken to read every column of its table.
    /// </para>
    /// <para>
    /// Comments may stand in it. A quote in one opens no literal, a line comment at the end is
    /// ended before the statement goes on, and a statement terminator at the end is left out.
    /// </para>
    /// <para>
    /// As the whole lambda it is the SQL as written. As a part of a larger expression it stands
    /// in parentheses. No null handling is derived from the text: a <typeparamref name="T" /> that
    /// is a value type says the SQL is never NULL, a <c>Nullable&lt;T&gt;</c> or a reference type
    /// that it can be.
    /// </para>
    /// </remarks>
    /// <param name="sql">The SQL. A value read from outside the lambda is read where the lambda is written.</param>
    /// <typeparam name="T">What the SQL evaluates to, for the lambda around it.</typeparam>
    /// <exception cref="InvalidOperationException">Always, when called: it is a marker.</exception>
    public static T Raw<T>(string sql) => throw new InvalidOperationException(SchemaKitStrings.RawIsAMarker);

    /// <summary>
    /// Takes a part of a lambda whose column has a type the provider's package has not measured:
    /// <c>when: x => Sql.Unchecked(x.Zone == home) &amp;&amp; x.Open</c>. It is read from the lambda and never called.
    /// </summary>
    /// <remarks>
    /// <para>
    /// A condition and a key mean what C# says of the lambda, for every column whose store type and C# type the
    /// provider's package has measured together. A value, or a second operand, beside any other column is refused when the model is
    /// built. Inside this marker it is taken, and the declaration means what the same lambda means in an EF
    /// Core query on that database, which may be something else than C# says.
    /// </para>
    /// <para>
    /// It is also the way to take <c>&lt;</c>, <c>&gt;</c>, <c>&lt;=</c> and <c>&gt;=</c> over an enum the database has a type for, which it
    /// orders by the labels as they were created there. And it takes a comparison with a value that the property's converter does not give back as it was, 70000 of
    /// an <c>int</c> with <c>HasConversion&lt;short&gt;()</c>. And it takes a key that joins what the database does not join to a text, an array
    /// on PostgreSQL, as EF Core's query has it, where SchemaKit knows of such a query.
    /// </para>
    /// <para>
    /// A cast to an interface or to <c>ValueType</c> is taken here alone, and so is one to <c>Enum</c> as a key. So is one to <c>object</c> written around a
    /// text or another class that a <c>+</c> joins, <c>Sql.Unchecked((object)x.Doc) + "1"</c>, unless that is declared as a type parameter, as the <c>Id</c> of an
    /// <c>Entity&lt;TKey&gt;</c> and <c>Sql.Raw&lt;string&gt;("…")</c> are: there the compiler writes the same cast itself, and it is taken anywhere. The cast has to stand inside. A
    /// comparison under <c>Enum</c> stays refused. For some of these casts EF Core has no query, and for some its query has another value than the declaration.
    /// </para>
    /// <para>
    /// Put it around the comparison, the <c>??</c> or the concatenation with that column and nothing more: the rest of the lambda keeps C#'s meaning. It
    /// is translated as if it were not there, so the declaration is the same object with it and without it. The one exception is a key that
    /// joins an array: an earlier version may have stored another text for it, and the index is dropped and created once then.
    /// It lifts no other refusal than these.
    /// </para>
    /// </remarks>
    /// <param name="part">The part of the lambda: a condition, a key, or the property by itself.</param>
    /// <typeparam name="T">The type of the part, which it keeps.</typeparam>
    /// <exception cref="InvalidOperationException">Always, when called: it is a marker.</exception>
    public static T Unchecked<T>(T part) => throw new InvalidOperationException(SchemaKitStrings.UncheckedIsAMarker);
}
