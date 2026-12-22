namespace CodoMetis.EFCore.SchemaKit.PostgreSQL;

// What a consumer reads when the PostgreSQL package refuses a model at the diff, beside the
// kernel's own findings in the same SchemaValidationException. Like the kernel's, these carry no
// experimental mark: they are caught and read, not implemented. Their ids are of the package's
// own range, SK4xxx (#44), and permanent once they ship, as are the names of their details.

/// <summary>
/// A declared object's SQL, written by hand, has a line break inside a quote that SchemaKit cannot
/// write any other way. EF Core's idempotent script indents every line of a statement, the lines
/// inside a quote too, and PostgreSQL keeps a quoted text as it was sent, so that script would
/// build another object than the plain script and <c>Migrate()</c> do.
/// </summary>
/// <remarks>
/// <para>
/// Most such texts are no finding: <c>x =&gt; x.Note == "first line\nsecond line"</c>, a literal
/// written by hand and a name are written on one line, which is the same object to PostgreSQL.
/// What is left is a literal behind <c>N</c>, <c>B</c> or <c>X</c>, one with <c>UESCAPE</c>, and
/// a quote that is never closed.
/// </para>
/// <para>
/// Refused on every path, not in an idempotent script alone: one model has one answer. A line
/// break between two words of SQL written by hand changes nothing and is not refused, nor is one
/// that ends a comment. A snapshot that holds such an object is read as it is, so that a migration
/// can take it out.
/// </para>
/// </remarks>
/// <param name="Table">The table, as the database names it: <c>app.notes</c>, or <c>notes</c> in the default schema.</param>
/// <param name="Object">The declared object.</param>
/// <param name="Part">What of the object it is: its <c>condition</c>, a <c>key</c>, an <c>element</c>.</param>
/// <param name="Quoted">The quoted text, with its quotes, each line break written as <c>\n</c> or <c>\r</c>.</param>
/// <param name="WayOut">What to write in the model instead.</param>
public sealed record LineBreakInQuotes(string Table, string Object, string Part, string Quoted, string WayOut)
    : SchemaDiagnostic(LineBreakInQuotes.DiagnosticId)
{
    /// <summary>The id of a line break inside something a statement quotes: <c>SK4001</c>.</summary>
    public const string DiagnosticId = "SK4001";

    /// <inheritdoc />
    public override string Message
        => $"{Id}: {Object} on the table '{Table}' has a line break inside a quote that cannot be written on one line for you, in its {Part}: {Quoted}. "
           + $"An idempotent script indents every line of a statement, inside a quote too, and would build another object than your model declares. {WayOut}";

    /// <summary><c>table</c>, <c>object</c>, <c>part</c>, <c>quoted</c> and <c>wayOut</c>, as the properties of the same names.</summary>
    public override IReadOnlyDictionary<string, string> Details => new Dictionary<string, string>(StringComparer.Ordinal)
    {
        ["table"] = Table,
        ["object"] = Object,
        ["part"] = Part,
        ["quoted"] = Quoted,
        ["wayOut"] = WayOut,
    };
}
