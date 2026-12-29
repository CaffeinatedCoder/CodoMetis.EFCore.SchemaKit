using System.Text.RegularExpressions;
using System.Xml.Linq;
using CodoMetis.EFCore.SchemaKit.Tests.Harness;

namespace CodoMetis.EFCore.SchemaKit.Tests.Conventions;

/// <summary>
/// Holds that CI runs every test project of the solution. <c>dotnet.yml</c> names the projects
/// of each lane, so that a project that ran no test fails its step; the other side of that is a
/// project nobody added to the list, whose tests pass on a laptop and are run by no lane. And it
/// holds what a pull request leaves out, which is the category <c>Nightly</c> and nothing else.
/// </summary>
/// <remarks>
/// The steps are run, with a command in <c>dotnet</c>'s place that records what it was called
/// with: a list read from the text would be satisfied by a name in a comment.
/// </remarks>
[TestClass]
public sealed class TestLaneConventionTests
{
    private static readonly WorkflowFile Build = WorkflowFile.Load("dotnet.yml");

    // Says what it was called with, and what a run that passed a test says: the steps read that back.
    private const string Recorder = "dotnet() { echo \"$*\" >> \"$CALLS\"; echo 'Passed:     1'; }\n";

    /// <summary>
    /// A <c>dotnet</c> for the lane on the newest upstream releases, which reads what a build left:
    /// <c>build</c> writes a <c>deps.json</c> with the versions <c>BUILT_EF</c>,
    /// <c>BUILT_SQLSERVER</c> and <c>BUILT_NPGSQL</c> where a build of the project puts it, and
    /// leaves out a package whose version is empty; <c>test</c> writes its call into <c>TESTED</c>,
    /// prints <c>SAYS</c> and returns <c>STATUS</c>.
    /// </summary>
    internal const string BuildingDotnet = """
        dotnet() {
          if [[ "$1" == build ]]; then
            local output
            output="$(dirname "$2")/bin/Release/net11.0"
            mkdir -p "$output"
            jq -n '{libraries: ([
                ["Microsoft.EntityFrameworkCore", $ENV.BUILT_EF], ["Microsoft.EntityFrameworkCore.Relational", $ENV.BUILT_EF],
                ["Microsoft.EntityFrameworkCore.SqlServer", $ENV.BUILT_SQLSERVER], ["Npgsql.EntityFrameworkCore.PostgreSQL", $ENV.BUILT_NPGSQL],
                ["Npgsql", "11.0.0"], ["MSTest.TestFramework", "4.5.3"]]
              | map(select(.[1] != "") | {(join("/")): {}}) | add)}' > "$output/$(basename "$2" .csproj).deps.json"
          else
            echo "$*" >> "$TESTED"
            echo "$SAYS"
            return "$STATUS"
          fi
        }

        """;

    /// <summary>
    /// The test projects the lane on the newest upstream releases leaves out: each takes another
    /// library's packages, which reference EF Core and Npgsql EF by ranges of their own.
    /// </summary>
    private static readonly string[] OnTheFloorAlone =
    [
        "test/CodoMetis.EFCore.SchemaKit.ValueRanges.Tests/CodoMetis.EFCore.SchemaKit.ValueRanges.Tests.csproj",
        "test/CodoMetis.EFCore.SchemaKit.Pgvector.Tests/CodoMetis.EFCore.SchemaKit.Pgvector.Tests.csproj",
    ];

    /// <summary>The lanes that run a project's offline tests, each with a row of its matrix for a project or a few.</summary>
    private static readonly string[] OfflineLanes = ["test", "test-newest-ef"];

    private static readonly string[] IntegrationLanes = ["integration", "integration-sqlserver"];

    /// <summary>
    /// What the test step of a lane calls <c>dotnet test</c> with, over every row of the lane's
    /// matrix where the step takes its projects from there.
    /// </summary>
    private static List<string> Calls(string job, string nightlyTests = "")
    {
        if (!OfflineLanes.Contains(job)) return Calls(job, "Integration tests", nightlyTests, "");

        StringAssert.Contains(Build.Step(job, "Test"), "PROJECTS: ${{ matrix.projects }}", $"The step of `{job}` does not take its projects from the matrix.");
        return [.. Build.Matrix(job, "projects").SelectMany(projects => Calls(job, "Test", nightlyTests, projects))];
    }

    private static List<string> Calls(string job, string step, string nightlyTests, string projects)
    {
        var folder = Directory.CreateTempSubdirectory("schemakit-lanes-").FullName;

        try
        {
            var calls = Path.Combine(folder, "calls.log");
            var newest = job == "test-newest-ef";
            var result = Build.RunStep(
                job, step, folder,
                new Dictionary<string, string>
                {
                    ["CALLS"] = calls,
                    ["TESTED"] = calls,
                    ["NIGHTLY_TESTS"] = nightlyTests,
                    ["PROJECTS"] = projects,
                    ["SCHEMAKIT_TEST_EF_VERSION"] = "11.0.4",
                    ["SCHEMAKIT_TEST_NPGSQL_EF_VERSION"] = "11.0.3",
                    ["BUILT_EF"] = "11.0.4",
                    ["BUILT_SQLSERVER"] = "11.0.4",
                    ["BUILT_NPGSQL"] = "11.0.3",
                    ["SAYS"] = "Passed:     1",
                    ["STATUS"] = "0",
                    ["GITHUB_STEP_SUMMARY"] = Path.Combine(folder, "summary.md"),
                },
                newest ? BuildingDotnet : Recorder);

            Assert.AreEqual(0, result.ExitCode, $"The step '{step}' of `{job}` failed with dotnet replaced:\n{result}");
            return [.. File.ReadAllLines(calls)];
        }
        finally
        {
            Directory.Delete(folder, recursive: true);
        }
    }

    /// <summary>The test projects of the solution, as paths from the root.</summary>
    internal static List<string> TestProjects()
    {
        var projects = XDocument.Load(Path.Combine(RepositoryLayout.Root, "CodoMetis.EFCore.SchemaKit.slnx"))
            .Descendants("Project")
            .Select(project => project.Attribute("Path")!.Value)
            .Where(path => path.StartsWith("test/", StringComparison.Ordinal))
            .ToList();

        // A pattern that finds no project would hold nothing: the four that are there are counted.
        Assert.IsGreaterThanOrEqualTo(4, projects.Count, "Fewer test projects than the solution holds: " + string.Join(", ", projects));
        return projects;
    }

    [TestMethod(DisplayName = "Every test project of the solution is run by the test lane, without its integration tests")]
    public void Every_test_project_of_the_solution_is_run_by_the_test_lane()
    {
        var calls = Calls("test");

        var missing = TestProjects()
            .Where(project => !calls.Any(call => call.StartsWith("test ", StringComparison.Ordinal)
                && call.Contains(project, StringComparison.Ordinal)
                && call.Contains("TestCategory!=Integration", StringComparison.Ordinal)))
            .ToList();

        Assert.IsEmpty(missing, "The `test` job of dotnet.yml does not run " + string.Join(", ", missing) + ". It ran:\n" + string.Join("\n", calls));
    }

    /// <summary>
    /// The lane on the newest EF Core and Npgsql EF runs every offline test of each project but the
    /// two named here (#498): a project added to the solution is in it, or is named with its reason.
    /// </summary>
    [TestMethod(DisplayName = "Every test project but the satellites is run on the newest upstream releases, without its integration tests")]
    public void Every_test_project_but_the_satellites_is_run_on_the_newest_upstream_releases()
    {
        var calls = Calls("test-newest-ef", "true");
        var projects = TestProjects();

        Assert.IsEmpty(OnTheFloorAlone.Except(projects).ToList(), "A project that is left out by name is not in the solution.");

        // The filter and nothing beside it: a longer one would leave out offline tests.
        var missing = projects.Except(OnTheFloorAlone)
            .Where(project => !calls.Any(call => call.StartsWith($"test {project} ", StringComparison.Ordinal)
                && call.Contains(" --filter TestCategory!=Integration --", StringComparison.Ordinal)
                && call.Contains(" --no-build ", StringComparison.Ordinal)))
            .ToList();

        Assert.IsEmpty(missing, "The `test-newest-ef` job of dotnet.yml does not run every offline test of " + string.Join(", ", missing)
            + " on the build it checked. It ran:\n" + string.Join("\n", calls));
    }

    [TestMethod(DisplayName = "Every test project with integration tests is run by a lane that has a server")]
    public void Every_test_project_with_integration_tests_is_run_by_an_integration_lane()
    {
        var calls = IntegrationLanes.SelectMany(lane => Calls(lane)).ToList();

        var withIntegrationTests = TestProjects()
            .Where(project => RepositoryLayout.Files().Any(file =>
                RepositoryLayout.Relative(file).StartsWith(Path.GetDirectoryName(project)!.Replace('\\', '/') + "/", StringComparison.Ordinal)
                && file.EndsWith(".cs", StringComparison.Ordinal)
                && File.ReadAllText(file).Contains("[TestCategory(\"Integration\")]", StringComparison.Ordinal)))
            .ToList();

        Assert.IsGreaterThanOrEqualTo(4, withIntegrationTests.Count, "Fewer projects with integration tests than there are: " + string.Join(", ", withIntegrationTests));

        var missing = withIntegrationTests
            .Where(project => !calls.Any(call => call.StartsWith("test ", StringComparison.Ordinal)
                && call.Contains(project, StringComparison.Ordinal)
                && call.Contains("TestCategory=Integration", StringComparison.Ordinal)))
            .ToList();

        Assert.IsEmpty(missing, "No integration lane of dotnet.yml runs " + string.Join(", ", missing) + ". They ran:\n" + string.Join("\n", calls));
    }

    /// <summary>
    /// The tests a pull request leaves out for the time they take (#552, #814) are run by every push
    /// to <c>main</c>, every night and on the commit a release is made of, by the offline lanes and
    /// by the integration lanes alike. The input is a yes or no the caller hands over; on an event of
    /// the workflow's own there is none, and the event says it.
    /// </summary>
    [TestMethod(DisplayName = "A push, the nightly run and a release run the tests a pull request leaves out")]
    public void A_push_the_nightly_run_and_a_release_run_the_tests_a_pull_request_leaves_out()
    {
        foreach (var lane in OfflineLanes.Concat(IntegrationLanes))
        {
            var (step, all) = OfflineLanes.Contains(lane) ? ("Test", "TestCategory!=Integration") : ("Integration tests", "TestCategory=Integration");

            Assert.IsTrue(
                Calls(lane, "false").All(call => call.Contains($" --filter {all}&TestCategory!=Nightly --", StringComparison.Ordinal)),
                $"`{lane}` does not leave out the category Nightly, and nothing else, on a pull request.");

            Assert.IsTrue(
                Calls(lane, "true").All(call => call.Contains($" --filter {all} --", StringComparison.Ordinal)),
                $"`{lane}` leaves tests out when it is asked for all of them.");

            StringAssert.Contains(Build.Step(lane, step), "NIGHTLY_TESTS: ${{ inputs.nightly-tests || github.event_name != 'pull_request' }}\n");
        }

        foreach (var (file, job) in new[] { ("nightly.yml", "main"), ("release.yml", "ci") })
            StringAssert.Matches(WorkflowFile.Load(file).Script(job), new Regex(@"(?m)^\s+with:\n\s+nightly-tests: true$"), $"The job `{job}` of {file} does not ask for every test.");
    }

    /// <summary>
    /// The lane every pull request has, one of pages alone too, runs what reads the pages and the
    /// instructions: the convention tests, the documentation tests and the test that reads the
    /// README beside the SQL Server package's findings. A filter that names no test passes, so each
    /// is held to a file that has what it names.
    /// </summary>
    [TestMethod(DisplayName = "What reads the pages is run by the lane every pull request has")]
    public void What_reads_the_pages_is_run_by_the_lane_every_pull_request_has()
    {
        const string root = "CodoMetis.EFCore.SchemaKit";
        var calls = Calls("pages", "Test", "", "");

        foreach (var (project, filter, file, named) in new[]
                 {
                     ($"{root}.Tests", ".Conventions.", "Conventions/ChangelogConsistencyTests.cs", $"namespace {root}.Tests.Conventions;"),
                     ($"{root}.PostgreSQL.Tests", ".Documentation.", "Documentation/DocumentationLinkTests.cs", $"namespace {root}.PostgreSQL.Tests.Documentation;"),
                     ($"{root}.SqlServer.Tests", "The_README_shows_the_details_as_its_sample_prints_them", "FindingWordsTests.cs", "public void The_README_shows_the_details_as_its_sample_prints_them()"),
                 })
        {
            Assert.IsTrue(
                calls.Any(call => call.StartsWith($"test test/{project}/{project}.csproj ", StringComparison.Ordinal) && call.Contains($" --filter FullyQualifiedName~{filter} --", StringComparison.Ordinal)),
                $"The `pages` job does not run {filter} of {project}. It ran:\n" + string.Join("\n", calls));
            StringAssert.Contains(File.ReadAllText(Path.Combine(RepositoryLayout.Root, "test", project, file)), named, "The filter names nothing in this file any more.");
        }
    }
}
