namespace CodoMetis.EFCore.SchemaKit.SqlServer.Internal;

/// <summary>
/// Marks a parameter whose lambda becomes a declaration's SQL, for the kernel's analyzer (#31):
/// what the translator refuses where the lambda is written is reported where it is compiled.
/// </summary>
/// <remarks>
/// Internal on purpose: the analyzer reads it by its name from the compiled assembly, in any
/// namespace (#426), so the public surface rc.1 freezes gains nothing. A package of its own
/// defines its own, of this shape: one constructor argument, a string, and where the parameter
/// takes less than any lambda the translator takes, the named argument <see cref="Role" />
/// (#409). The translator's refusal stays, for a compiler that runs no analyzer.
/// </remarks>
/// <param name="spelling">The <see cref="SqlSpelling.Provider" /> of the spelling the lambda is written in.</param>
[AttributeUsage(AttributeTargets.Parameter, Inherited = false)]
internal sealed class DeclarationLambdaAttribute(string spelling) : Attribute
{
    /// <summary>The role of a parameter that takes one property and nothing else, whose column the declaration names.</summary>
    public const string Path = "Path";

    /// <summary>The role of a condition in the forms SQL Server takes in the filter of an index.</summary>
    public const string SqlServerFilter = "SqlServerFilter";

    /// <summary>The provider of the spelling the lambda is written in.</summary>
    public string Spelling { get; } = spelling;

    /// <summary>
    /// Which of the lambdas the translator takes the parameter takes, where its factory refuses
    /// the others where the lambda is written: <see cref="Path" /> for a key and a carried
    /// column, <see cref="SqlServerFilter" /> for a condition; null where it takes every one. The
    /// analyzer reads the role by its name and its text, and has no rule for a role it does not
    /// know.
    /// </summary>
    public string? Role { get; set; }
}
