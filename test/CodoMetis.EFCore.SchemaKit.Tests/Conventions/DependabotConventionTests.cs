using System.Text.RegularExpressions;
using CodoMetis.EFCore.SchemaKit.Tests.Harness;

namespace CodoMetis.EFCore.SchemaKit.Tests.Conventions;

/// <summary>
/// Holds that Dependabot sees every test project's packages (#236), and that it leaves the
/// analyzer's Roslyn reference alone (#481).
/// </summary>
/// <remarks>
/// <para>
/// A test project is a project file directly under a folder of <c>test/</c>. What is deeper, the
/// smoke test's consumers and the 5.x fixture, pins what it measures and has no entry on purpose.
/// </para>
/// <para>
/// An entry's job updates every project file its directories reach through
/// <c>ProjectReference</c>, under that entry's own ignores: the job of the test projects' entry
/// raised the analyzer's Roslyn from 4.14.0 to 5.12.0 (#423), while the entry for
/// <c>/analyzers/*</c> ignored <c>Microsoft.CodeAnalysis*</c> and governed its own job alone.
/// </para>
/// </remarks>
[TestClass]
public sealed class DependabotConventionTests
{
    private static readonly Regex TestProject = new(@"^test/[^/]+/[^/]+\.csproj$");

    private static readonly Regex ProjectReference = new("<ProjectReference\\s+Include=\"([^\"]+)\"");

    private const string Analyzer = "analyzers/CodoMetis.EFCore.SchemaKit.Analyzers/CodoMetis.EFCore.SchemaKit.Analyzers.csproj";

    /// <summary>The packages that are the analyzer's Roslyn: its floor (CLAUDE.md, #31).</summary>
    private static readonly string[] Roslyn = ["Microsoft.CodeAnalysis.CSharp", "Microsoft.CodeAnalysis.Analyzers"];

    private sealed record Ignore(string Name, bool Limited);

    private sealed record Entry(int Line, List<string> Directories, List<Ignore> Ignores);

    private static List<Entry> NuGetEntries()
        => NuGetEntries(File.ReadAllLines(Path.Combine(RepositoryLayout.Root, ".github", "dependabot.yml")));

    [TestMethod(DisplayName = "Every test project with a package reference has a NuGet entry in dependabot.yml")]
    public void Every_test_project_has_a_dependabot_entry()
    {
        var directories = NuGetEntries().SelectMany(entry => entry.Directories).ToList();

        var projects = RepositoryLayout.Files()
            .Where(file => TestProject.IsMatch(RepositoryLayout.Relative(file)))
            .Where(file => File.ReadAllText(file).Contains("<PackageReference", StringComparison.Ordinal))
            .Select(file => "/" + RepositoryLayout.Relative(Path.GetDirectoryName(file)!))
            .ToList();
        var missing = projects.Where(folder => !directories.Any(pattern => Covers(pattern, folder))).ToList();

        // A pattern that finds no project would hold nothing: the four that are there are counted.
        Assert.IsGreaterThanOrEqualTo(4, projects.Count, "Fewer test projects with package references than test/ holds: " + string.Join(", ", projects));

        Assert.IsEmpty(missing, "No NuGet entry in .github/dependabot.yml for " + string.Join(", ", missing) + ".");
    }

    [TestMethod(DisplayName = "Every NuGet entry whose projects reach the analyzer ignores its Roslyn, every update of it")]
    public void Every_entry_that_reaches_the_analyzer_ignores_its_Roslyn()
    {
        var projects = RepositoryLayout.Files()
            .Select(RepositoryLayout.Relative)
            .Where(path => path.EndsWith(".csproj", StringComparison.Ordinal))
            .ToList();
        Assert.Contains(Analyzer, projects, "The analyzer's project is not where this test looks for it.");

        var reaching = new List<string>();
        var failures = new List<string>();
        foreach (var entry in NuGetEntries())
        {
            var own = projects.Where(path => entry.Directories.Any(pattern => Beneath(pattern, path))).ToList();
            var reached = Closure(own);
            if (!reached.Contains(Analyzer))
                continue;

            var where = $"the entry at line {entry.Line} ({string.Join(", ", entry.Directories)})";
            reaching.Add(where);
            foreach (var package in Roslyn)
            {
                // An ignore limited to some versions or update types lets the others through.
                if (!entry.Ignores.Any(ignore => !ignore.Limited && Matches(ignore.Name, package)))
                    failures.Add($"{where} reaches the analyzer and does not ignore every update of {package}");
            }
        }

        // The walk is of something: the analyzer's own entry, the test projects' and src/'s
        // (the kernel's project references the analyzer, to pack it).
        Assert.IsGreaterThanOrEqualTo(3, reaching.Count, "Fewer entries reach the analyzer than reference it: " + string.Join("; ", reaching));

        Assert.IsEmpty(
            failures,
            string.Join(Environment.NewLine, failures) + Environment.NewLine
            + "Its Roslyn reference is the oldest compiler that runs it (CLAUDE.md, the analyzer); "
            + "add `- dependency-name: \"Microsoft.CodeAnalysis*\"` to the entry's ignore list.");
    }

    // The project files a set of project files reaches through ProjectReference, themselves included.
    private static HashSet<string> Closure(IEnumerable<string> start)
    {
        var seen = new HashSet<string>(StringComparer.Ordinal);
        var queue = new Queue<string>(start);
        while (queue.TryDequeue(out var project))
        {
            if (!seen.Add(project))
                continue;

            var full = Path.Combine(RepositoryLayout.Root, project);
            if (!File.Exists(full))
                continue;

            foreach (Match reference in ProjectReference.Matches(File.ReadAllText(full)))
            {
                var target = Path.GetFullPath(
                    reference.Groups[1].Value.Replace('\\', Path.DirectorySeparatorChar),
                    Path.GetDirectoryName(full)!);
                queue.Enqueue(RepositoryLayout.Relative(target));
            }
        }

        return seen;
    }

    // The NuGet entries, each with its `directory:` or the items of its `directories:`, and its
    // ignores. The file is ours and written one way, so a reader of that way is enough; an entry it
    // cannot read is a miss.
    private static List<Entry> NuGetEntries(string[] lines)
    {
        var entries = new List<Entry>();
        Entry? current = null;
        var list = "";
        for (var number = 1; number <= lines.Length; number++)
        {
            var line = lines[number - 1].Split('#')[0].TrimEnd();
            var text = line.Trim();
            if (text.StartsWith("- package-ecosystem:", StringComparison.Ordinal))
            {
                current = text.EndsWith("nuget", StringComparison.Ordinal) ? new Entry(number, [], []) : null;
                if (current is not null)
                    entries.Add(current);
                list = "";
            }
            else if (current is null || text.Length == 0) { }
            else if (text.StartsWith("directory:", StringComparison.Ordinal))
                current.Directories.Add(text["directory:".Length..].Trim());
            else if (text is "directories:" or "ignore:")
                list = text;
            else if (list == "directories:" && text.StartsWith("- ", StringComparison.Ordinal))
                current.Directories.Add(text[2..].Trim());
            else if (list == "ignore:" && text.StartsWith("- dependency-name:", StringComparison.Ordinal))
                current.Ignores.Add(new Ignore(text["- dependency-name:".Length..].Trim().Trim('"'), Limited: false));
            else if (list == "ignore:" && current.Ignores.Count > 0
                     && (text.StartsWith("update-types:", StringComparison.Ordinal) || text.StartsWith("versions:", StringComparison.Ordinal)))
                current.Ignores[^1] = current.Ignores[^1] with { Limited = true };
            else
                list = "";
        }

        return entries;
    }

    // Dependabot's patterns: a `*` is one folder.
    private static bool Covers(string pattern, string folder)
        => Regex.IsMatch(folder, "^" + Regex.Escape(pattern.TrimEnd('/')).Replace(@"\*", "[^/]+") + "$");

    // A project file in a folder the pattern covers, or beneath one: the updater discovers the
    // projects beneath its directory.
    private static bool Beneath(string pattern, string project)
    {
        var folder = "/" + project;
        do
        {
            folder = folder[..folder.LastIndexOf('/')];
            if (Covers(pattern, folder.Length == 0 ? "/" : folder))
                return true;
        }
        while (folder.Length > 0);

        return false;
    }

    // A dependency name against an ignore's name, where `*` is any text.
    private static bool Matches(string pattern, string name)
        => Regex.IsMatch(name, "^" + Regex.Escape(pattern).Replace(@"\*", ".*") + "$", RegexOptions.IgnoreCase);
}
