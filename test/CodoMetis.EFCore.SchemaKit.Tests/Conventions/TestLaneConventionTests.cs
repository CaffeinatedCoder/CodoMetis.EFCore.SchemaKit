using System.Text.RegularExpressions;
using System.Xml.Linq;
using CodoMetis.EFCore.SchemaKit.Tests.Harness;

namespace CodoMetis.EFCore.SchemaKit.Tests.Conventions;

/// <summary>
/// Holds that CI runs every test project of the solution. <c>dotnet.yml</c> names the projects
/// of each lane, so that a project that ran no test fails its step; the other side of that is a
/// project nobody added to the list, whose tests pass on a laptop and are run by no lane.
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

    private static List<string> Calls(string job, string step, string nightlyTests = "")
    {
        var folder = Directory.CreateTempSubdirectory("schemakit-lanes-").FullName;

        try
        {
            var calls = Path.Combine(folder, "calls.log");
            var result = Build.RunStep(job, step, folder, new Dictionary<string, string> { ["CALLS"] = calls, ["NIGHTLY_TESTS"] = nightlyTests }, Recorder);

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
        var calls = Calls("test", "Test");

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
        var folder = Directory.CreateTempSubdirectory("schemakit-lanes-").FullName;

        try
        {
            var tested = Path.Combine(folder, "tested.txt");
            var result = Build.RunStep(
                "test-newest-ef", "Test", folder,
                new Dictionary<string, string>
                {
                    ["SCHEMAKIT_TEST_EF_VERSION"] = "11.0.4",
                    ["SCHEMAKIT_TEST_NPGSQL_EF_VERSION"] = "11.0.3",
                    ["BUILT_EF"] = "11.0.4",
                    ["BUILT_SQLSERVER"] = "11.0.4",
                    ["BUILT_NPGSQL"] = "11.0.3",
                    ["TESTED"] = tested,
                    ["SAYS"] = "Passed:     1",
                    ["STATUS"] = "0",
                    ["GITHUB_STEP_SUMMARY"] = Path.Combine(folder, "summary.md"),
                },
                BuildingDotnet);

            Assert.AreEqual(0, result.ExitCode, $"The step 'Test' of `test-newest-ef` failed with dotnet replaced:\n{result}");

            var calls = File.ReadAllLines(tested);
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
        finally
        {
            Directory.Delete(folder, recursive: true);
        }
    }

    [TestMethod(DisplayName = "Every test project with integration tests is run by a lane that has a server")]
    public void Every_test_project_with_integration_tests_is_run_by_an_integration_lane()
    {
        var calls = Calls("integration", "Integration tests").Concat(Calls("integration-sqlserver", "Integration tests")).ToList();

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
    /// The live tests a pull request leaves out for the time they take (#552) are run every night
    /// and on the commit a release is made of. The input is a yes or no the caller hands over, and
    /// a runner hands the step an empty text for one that is not there, which a push and a pull
    /// request are.
    /// </summary>
    [TestMethod(DisplayName = "The nightly run and a release run the live tests a pull request leaves out")]
    public void The_nightly_run_and_a_release_run_the_live_tests_a_pull_request_leaves_out()
    {
        foreach (var lane in new[] { "integration", "integration-sqlserver" })
        {
            foreach (var notAsked in new[] { "", "false" })
                Assert.IsTrue(
                    Calls(lane, "Integration tests", notAsked).All(call => call.Contains(" --filter TestCategory=Integration&TestCategory!=Nightly --", StringComparison.Ordinal)),
                    $"`{lane}` does not leave out the category Nightly, and nothing else, for '{notAsked}'.");

            Assert.IsTrue(
                Calls(lane, "Integration tests", "true").All(call => call.Contains(" --filter TestCategory=Integration --", StringComparison.Ordinal)),
                $"`{lane}` leaves live tests out when it is asked for all of them.");

            StringAssert.Contains(Build.Step(lane, "Integration tests"), "NIGHTLY_TESTS: ${{ inputs.nightly-tests }}");
        }

        foreach (var (file, job) in new[] { ("nightly.yml", "main"), ("release.yml", "ci") })
            StringAssert.Matches(WorkflowFile.Load(file).Script(job), new Regex(@"(?m)^\s+with:\n\s+nightly-tests: true$"), $"The job `{job}` of {file} does not ask for every live test.");
    }

    /// <summary>A test of the category Nightly without the other one is an offline test to the lanes, and would be run without a server.</summary>
    [TestMethod(DisplayName = "A nightly test is an integration test")]
    public void A_nightly_test_is_an_integration_test()
    {
        const string nightly = "[TestCategory(\"Nightly\")]";
        var files = RepositoryLayout.Files()
            .Where(file => file.EndsWith(".cs", StringComparison.Ordinal) && !file.EndsWith("TestLaneConventionTests.cs", StringComparison.Ordinal) && File.ReadAllText(file).Contains(nightly, StringComparison.Ordinal))
            .ToList();

        Assert.IsGreaterThanOrEqualTo(2, files.Count, "The premise: the two packages' grids.");
        foreach (var file in files)
            StringAssert.Matches(File.ReadAllText(file), new Regex(@"(?m)^\[TestCategory\(""Integration""\)\]"), $"{RepositoryLayout.Relative(file)}: the class is not of the category Integration.");
    }
}
