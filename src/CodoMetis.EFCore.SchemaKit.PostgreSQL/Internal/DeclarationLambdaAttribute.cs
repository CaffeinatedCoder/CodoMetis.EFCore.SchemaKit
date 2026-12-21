namespace CodoMetis.EFCore.SchemaKit.PostgreSQL.Internal;

/// <summary>
/// Marks a parameter whose lambda becomes a declaration's SQL, for the kernel's analyzer (#31):
/// what the translator refuses where the lambda is written is reported where it is compiled.
/// </summary>
/// <remarks>
/// Internal on purpose: the analyzer reads it by its name from the compiled assembly, in any
/// namespace (#426), so the public surface rc.1 freezes gains nothing. A package of its own
/// defines its own, of this shape: one constructor argument, a string. The translator's refusal
/// stays, for a compiler that runs no analyzer.
/// </remarks>
/// <param name="spelling">The <see cref="SqlSpelling.Provider" /> of the spelling the lambda is written in.</param>
[AttributeUsage(AttributeTargets.Parameter, Inherited = false)]
internal sealed class DeclarationLambdaAttribute(string spelling) : Attribute
{
    /// <summary>The provider of the spelling the lambda is written in.</summary>
    public string Spelling { get; } = spelling;
}
