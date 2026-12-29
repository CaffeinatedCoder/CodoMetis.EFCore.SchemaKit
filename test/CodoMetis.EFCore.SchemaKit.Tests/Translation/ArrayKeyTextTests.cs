using System.Text.RegularExpressions;
using CodoMetis.EFCore.SchemaKit.Tests.Integration;

namespace CodoMetis.EFCore.SchemaKit.Tests.Translation;

/// <summary>
/// A key that joins an array inside <c>Sql.Unchecked</c> (issue 756) is EF Core's own text for the same lambda, cast for cast and <c>COALESCE</c> for
/// <c>COALESCE</c>, in every group of <see cref="ArrayKeyGridLiveTests" />, or it is refused. Nothing here asks what the server makes of it.
/// </summary>
[TestClass]
public sealed partial class ArrayKeyTextTests
{
    // The package has each join in parentheses and the query none, and a member's cast is written by its dialect as "::text" and by the query as a CAST.
    private static string Bare(string sql) => Aside().Replace(sql.Replace("CAST(\"Doc\" -> 'El' AS text)", "(\"Doc\" -> 'El')::text", StringComparison.Ordinal), "").ToLowerInvariant();

    [GeneratedRegex(@"[()\s]")]
    private static partial Regex Aside();

    [TestMethod]
    [TestCategory("Nightly")]
    [DataRow(false)]
    [DataRow(true)]
    public void A_key_in_the_marker_is_the_text_of_the_query_or_refused(bool ofFour)
    {
        List<string> wrong = [];
        var (same, refused, without) = (0, 0, 0);
        foreach (var asked in ArrayKeyGridLiveTests.Ask(ArrayKeyGridLiveTests.Chains(ofFour)))
        {
            if (asked.Query is null) without++;
            if (asked.Key is null) refused++;
            else if (asked.Query is null) wrong.Add($"{asked.Name}: {asked.Key} is taken, and EF Core has no query");
            else if (Bare(asked.Key) == Bare(asked.Query)) same++;
            else wrong.Add($"{asked.Name}: {asked.Key}, and the query has {asked.Query}");
        }

        Assert.IsEmpty(wrong, $"{wrong.Count}:\n{string.Join("\n", wrong.Take(40))}");
        Assert.IsGreaterThan(5000, same);
        Assert.IsGreaterThan(without, refused);
        Assert.IsGreaterThan(700, without);
    }
}
