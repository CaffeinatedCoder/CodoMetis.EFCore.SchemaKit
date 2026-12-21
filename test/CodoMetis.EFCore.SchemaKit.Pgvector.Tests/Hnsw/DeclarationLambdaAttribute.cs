namespace HnswSatellite.Internal;

/// <summary>
/// Marks a parameter whose lambda becomes a declaration's SQL, for the kernel's analyzer: what
/// the translator refuses where the lambda is written is reported where it is compiled.
/// </summary>
/// <remarks>
/// The satellite's own marker, as a package outside the repository writes one (#426). The
/// analyzer takes an attribute of this name from any namespace, with one constructor argument, a
/// string: the <see cref="CodoMetis.EFCore.SchemaKit.SqlSpelling.Provider" /> of the spelling the
/// lambda is translated with, here the PostgreSQL package's (<c>PgSchema.Spelling</c>), and the
/// named argument <see cref="Role" /> where the parameter takes less than any lambda the
/// translator takes (#409): the key of an <c>hnsw</c> index is one property. It is in
/// a namespace that is not SchemaKit's, as another package's would be, so that the tests hold
/// that the analyzer finds it there. Internal: nothing public is added for it.
/// </remarks>
/// <param name="spelling">The provider of the spelling the lambda is translated with.</param>
[AttributeUsage(AttributeTargets.Parameter, Inherited = false)]
internal sealed class DeclarationLambdaAttribute(string spelling) : Attribute
{
    /// <summary>The role of a parameter that takes one property and nothing else, which the analyzer knows by this text.</summary>
    public const string Path = "Path";

    /// <summary>The provider of the spelling the lambda is translated with.</summary>
    public string Spelling { get; } = spelling;

    /// <summary>Which of the lambdas the translator takes the parameter takes; null where it takes every one.</summary>
    public string? Role { get; set; }
}
