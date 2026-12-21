namespace CodoMetis.EFCore.SchemaKit.PostgreSQL;

// What a consumer reads when the PostgreSQL package refuses a model at the diff, beside the
// kernel's own findings in the same SchemaValidationException. Like the kernel's, these carry no
// experimental mark: they are caught and read, not implemented. Their ids are of the package's
// own range, SK4xxx (#44), and permanent once they ship, as are the names of their details.

/// <summary>
/// Row guards call a function the model does not declare. A guard brings nothing in passing: the
/// function is an object of the model, declared once, and the message has the line to write.
/// </summary>
/// <param name="Function">The function the guards call, with its schema: <c>public.codometis_row_constraint</c>.</param>
/// <param name="Guards">The guards that call it, as the model declares them.</param>
/// <param name="Declaration">The line that declares it.</param>
public sealed record RowConstraintFunctionNotDeclared(string Function, string Guards, string Declaration)
    : SchemaDiagnostic(RowConstraintFunctionNotDeclared.DiagnosticId)
{
    /// <summary>The id of a row guard's function the model does not declare: <c>SK4001</c>.</summary>
    public const string DiagnosticId = "SK4001";

    /// <inheritdoc />
    public override string Message
        => $"{Id}: the function '{Function}' is what these row guards call, and the model does not declare it: {Guards}. " +
           $"Declare it on the model, in OnModelCreating: {Declaration}";

    /// <summary><c>function</c>, <c>guards</c> and <c>declaration</c>, as the properties of the same names.</summary>
    public override IReadOnlyDictionary<string, string> Details => new Dictionary<string, string>(StringComparer.Ordinal)
    {
        ["function"] = Function,
        ["guards"] = Guards,
        ["declaration"] = Declaration,
    };
}
