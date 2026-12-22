using System.Text.RegularExpressions;
using CodoMetis.EFCore.SchemaKit.Tests.Harness;

namespace CodoMetis.EFCore.SchemaKit.PostgreSQL.Tests.Documentation;

/// <summary>
/// <c>docs/moving-from-complexindexes-5x.md</c> as a promise (#73, #10): every public entry point
/// of 5.6.0 has a row, and every row names a test that holds what it says, or says that none does.
/// A row left out is a call whose compiler error leads nowhere, and a row without a test is a
/// migration nobody has seen.
/// </summary>
[TestClass]
public sealed partial class MovingGuideTests
{
    private const string EntryPoints = "ComplexIndexes5xEntryPoints.txt";

    private static readonly string Guide = Path.Combine(Markdown.Root, "docs", "moving-from-complexindexes-5x.md");

    /// <summary>The last column of a table that says what a call becomes.</summary>
    private const string HeldBy = "Held by";

    /// <summary>The second column of a table of what has no replacement, whose rows no test can hold.</summary>
    private const string Gone = "Why it is gone";

    /// <summary>What a cell says where nothing holds the row. It is the start of the cell: the rest may say more.</summary>
    private const string NoTest = "No test";

    [GeneratedRegex(@"(?<!\\)\|")]
    private static partial Regex CellSeparator();

    [GeneratedRegex(@"`([^`\n]+)`")]
    private static partial Regex InlineCode();

    [GeneratedRegex(@"\b([A-Z][A-Za-z0-9]*)(?:<[^<>()]*>)?\(")]
    private static partial Regex Call();

    /// <summary>
    /// A test as a page names it: a class, or a method, which is a sentence. Four underscores tell
    /// it from the name of an index or a collation, which a page writes too.
    /// </summary>
    [GeneratedRegex(@"^(?:[A-Z][A-Za-z0-9]*Tests|[A-Z][A-Za-z0-9]*(?:_[A-Za-z0-9]+){4,})$")]
    private static partial Regex TestName();

    [GeneratedRegex(@"\b(?:class|void|Task)\s+([A-Z][A-Za-z0-9_]*)")]
    private static partial Regex DeclaredName();

    private sealed record Row(int Line, string[] Header, string[] Cells)
    {
        public override string ToString() => $"line {Line}: {Cells[0]}";
    }

    /// <summary>The rows of the tables whose first column is 5.x's API.</summary>
    private static IReadOnlyList<Row> Rows { get; } = [.. Read(Guide)];

    private static IEnumerable<Row> Read(string page)
    {
        string[]? header = null;
        var number = 0;
        foreach (var line in File.ReadLines(page))
        {
            number++;
            if (!line.StartsWith('|'))
            {
                header = null;
                continue;
            }

            string[] cells = [.. CellSeparator().Split(line)[1..^1].Select(cell => cell.Trim())];
            if (header is null)
                header = cells;
            else if (header[0] == "5.x" && !cells.All(cell => cell.All(c => c is '-' or ':')))
                yield return new Row(number, header, cells);
        }
    }

    private static IReadOnlyList<string> Published { get; } =
    [
        .. File.ReadLines(Path.Combine(Markdown.Root, "test", "CodoMetis.EFCore.SchemaKit.PostgreSQL.Tests", "Documentation", EntryPoints))
            .Where(line => line.Length > 0 && !line.StartsWith('#')).Distinct(),
    ];

    private static IReadOnlySet<string> Tests { get; } = RepositoryLayout.Files()
        .Where(file => file.EndsWith(".cs", StringComparison.Ordinal) && RepositoryLayout.Relative(file).StartsWith("test/", StringComparison.Ordinal))
        .SelectMany(file => DeclaredName().Matches(File.ReadAllText(file)).Select(match => match.Groups[1].Value))
        .ToHashSet(StringComparer.Ordinal);

    private static IEnumerable<string> Code(string text) => InlineCode().Matches(text).Select(match => match.Groups[1].Value);

    [TestMethod(DisplayName = "Every public entry point of 5.6.0 has a row in the guide")]
    public void Every_entry_point_of_5x_has_a_row()
    {
        Assert.IsGreaterThan(80, Published.Count, $"{EntryPoints} is no longer read.");

        var first = Rows.SelectMany(row => Code(row.Cells[0])).ToList();
        var missing = Published.Where(name => !first.Any(code => Names(code, name))).ToList();

        Assert.IsEmpty(missing, $"5.6.0 has these and no row of {Markdown.Relative(Guide)} names them in its first column: {string.Join(", ", missing)}");

        static bool Names(string code, string name) => name.EndsWith("()", StringComparison.Ordinal)
            ? Call().Matches(code).Any(call => call.Groups[1].Value == name[..^2])
            : Regex.IsMatch(code, $@"(?<![A-Za-z0-9_]){Regex.Escape(name)}(?![A-Za-z0-9_])");
    }

    /// <summary>The other way round: the first column is read by nothing else, so a mistyped call in it would stand.</summary>
    [TestMethod(DisplayName = "Every call the guide's 5.x columns name is 5.6.0's")]
    public void Every_call_of_a_5x_column_is_5xs()
    {
        // A lambda of the column calls C#'s own method.
        var published = Published.Select(name => name.Replace("()", "", StringComparison.Ordinal).Split('.')[^1]).Append("ToLower").ToHashSet(StringComparer.Ordinal);
        var unknown = Rows.SelectMany(row => Code(row.Cells[0]).SelectMany(code => Call().Matches(code)).Select(call => call.Groups[1].Value).Where(name => !published.Contains(name)).Select(name => $"{name}() ({row})")).ToList();

        unknown.AddRange(DocumentationApiTests.ComplexIndexes5x.Where(name => !published.Contains(name)).Select(name => $"{name}() ({nameof(DocumentationApiTests)}'s list)"));

        Assert.IsEmpty(unknown, $"No package of 5.6.0 has these: {string.Join(", ", unknown)}");
    }

    [TestMethod(DisplayName = "Every row of the guide names a test that holds it, or says there is none")]
    public void Every_row_names_the_test_that_holds_it()
    {
        Assert.IsGreaterThan(50, Rows.Count, "The guide's tables are no longer read.");

        var held = Rows.Where(row => row.Header[1] != Gone).ToList();
        var without = held.Where(row => row.Header[^1] != HeldBy
            || (!row.Cells[^1].StartsWith(NoTest, StringComparison.Ordinal) && !Code(row.Cells[^1]).Any(code => TestName().IsMatch(code)))).ToList();

        Assert.IsEmpty(without, $"These rows name no test and do not say \"{NoTest}\":\n{string.Join("\n", without)}");
    }

    /// <summary>A test a page names is there. A renamed one would leave the sentence with nothing behind it.</summary>
    [TestMethod(DisplayName = "Every test a page names exists")]
    public void Every_test_a_page_names_exists()
    {
        var pages = Markdown.Pages().Where(page => Markdown.Relative(page) is "README.md" || !Markdown.Relative(page).EndsWith("CHANGELOG.md", StringComparison.Ordinal) && Markdown.Relative(page).Contains('/')).ToList();
        var named = pages.SelectMany(page => Code(File.ReadAllText(page)).Where(code => TestName().IsMatch(code)).Select(name => (Page: Markdown.Relative(page), Name: name))).Distinct().ToList();

        Assert.IsGreaterThan(30, named.Count, "The names of tests are no longer read from the pages.");

        var missing = named.Where(test => !Tests.Contains(test.Name)).Select(test => $"{test.Name} ({test.Page})").ToList();
        Assert.IsEmpty(missing, $"No test has these names: {string.Join(", ", missing)}");
    }
}
