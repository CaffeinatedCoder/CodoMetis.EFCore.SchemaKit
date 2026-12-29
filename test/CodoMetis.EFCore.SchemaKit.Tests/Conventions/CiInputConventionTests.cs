using System.Collections.Concurrent;
using System.Text.Json;
using System.Text.RegularExpressions;
using CodoMetis.EFCore.SchemaKit.Tests.Harness;

namespace CodoMetis.EFCore.SchemaKit.Tests.Conventions;

/// <summary>
/// Holds the inputs of CI that change without a diff to their two answers: the SDK is pinned by
/// <c>global.json</c>, and what still floats is run every night, with a failure reported. Ported
/// from <c>EFCore.ComplexIndexes</c>.
/// </summary>
/// <remarks>
/// Both decay without a sign. A job that goes back to <c>dotnet-version: 11.0.x</c> builds with
/// whatever band the runner has that day, and passes; a nightly run whose report no longer sees
/// one of its parts stays green while that part fails every night.
/// </remarks>
[TestClass]
public sealed class CiInputConventionTests
{
    private const string NightlyWorkflow = "nightly.yml";

    private const string BuildWorkflow = "dotnet.yml";

    private const string ReportJob = "report";

    /// <summary>The lane that runs the consumer smoke tests on the newest upstream releases the packages take.</summary>
    private const string SmokeLane = "smoke-newest-ef";

    /// <summary>The lane that runs the offline tests on them (#498).</summary>
    private const string TestLane = "test-newest-ef";

    /// <summary>
    /// An upstream package one of ours references by a range, with the step that finds its newest
    /// release and the variable each lane gets it in.
    /// </summary>
    private sealed record Upstream(string Step, string Package, string Project, string SmokeVariable, string TestVariable)
    {
        public string Variable(string lane) => lane == SmokeLane ? SmokeVariable : TestVariable;
    }

    private static readonly Upstream EfCore = new(
        "Newest EF Core the packages take", "Microsoft.EntityFrameworkCore.Relational",
        "src/CodoMetis.EFCore.SchemaKit/CodoMetis.EFCore.SchemaKit.csproj",
        "SMOKE_EF_VERSION", "SCHEMAKIT_TEST_EF_VERSION");

    private static readonly Dictionary<string, string> NoVersions = [];

    private static readonly Upstream NpgsqlEf = new(
        "Newest Npgsql EF the packages take", "Npgsql.EntityFrameworkCore.PostgreSQL",
        "src/CodoMetis.EFCore.SchemaKit.PostgreSQL/CodoMetis.EFCore.SchemaKit.PostgreSQL.csproj",
        "SMOKE_NPGSQL_EF_VERSION", "SCHEMAKIT_TEST_NPGSQL_EF_VERSION");

    /// <summary>
    /// The smoke lane's tests, each step with the script it runs (#418) and what that script takes:
    /// the PostgreSQL package's and the SQL Server package's, each on the versions the steps before
    /// them found.
    /// </summary>
    private static readonly (string Step, string Script, Upstream[] Takes)[] SmokeTests =
    [
        ("Smoke test (PostgreSQL)", "test/ConsumerSmokeTest/run.sh", [EfCore, NpgsqlEf]),
        ("Smoke test (SQL Server)", "test/ConsumerSmokeTest/SqlServer/run.sh", [EfCore]),
    ];

    /// <summary>
    /// The pin CLAUDE.md states: the first release of a feature band, its patches let through, and
    /// no prerelease SDK. A machine with only a prerelease SDK cannot build here, on purpose.
    /// </summary>
    [TestMethod(DisplayName = "global.json pins the SDK to a feature band and takes no prerelease")]
    public void Global_json_pins_the_sdk_to_a_feature_band()
    {
        var path = Path.Combine(RepositoryLayout.Root, "global.json");

        Assert.IsTrue(File.Exists(path), "No global.json at the repository's root, so CI builds with whichever SDK the runner has.");

        using var document = JsonDocument.Parse(File.ReadAllText(path));
        var sdk = document.RootElement.GetProperty("sdk");

        StringAssert.Matches(
            sdk.GetProperty("version").GetString(), new Regex(@"^\d+\.\d+\.\d00$"),
            "global.json's sdk.version is not the first release of a feature band (x.y.z00). With rollForward "
            + "latestPatch, that is what pins the band and lets its patches through.");

        Assert.AreEqual(
            "latestPatch", sdk.TryGetProperty("rollForward", out var rollForward) ? rollForward.GetString() : null,
            "global.json's rollForward is not latestPatch. A wider one lets a new feature band, with its compiler "
            + "and its NuGet, arrive without a pull request.");

        Assert.IsTrue(
            sdk.TryGetProperty("allowPrerelease", out var prerelease) && prerelease.ValueKind == JsonValueKind.False,
            "global.json's allowPrerelease is not false. Without it a prerelease SDK of the band satisfies the pin, "
            + "and what a contributor builds with is not what CI builds with.");
    }

    [TestMethod(DisplayName = "Every job that builds the repository takes its SDK from global.json")]
    public void Every_job_that_builds_the_repository_takes_its_sdk_from_global_json()
    {
        var floating = new List<string>();
        var building = 0;

        foreach (var fileName in WorkflowFile.All())
        {
            var workflow = WorkflowFile.Load(fileName);

            foreach (var job in workflow.Jobs.Keys)
            {
                var script = workflow.Script(job);

                // A job with no checkout has no global.json to read: release.yml's `publish` pushes
                // what `verify` built.
                if (!script.Contains("actions/setup-dotnet@", StringComparison.Ordinal)
                    || !script.Contains("actions/checkout@", StringComparison.Ordinal))
                    continue;

                building++;

                if (!script.Contains("global-json-file: global.json", StringComparison.Ordinal)
                    || script.Contains("dotnet-version:", StringComparison.Ordinal))
                    floating.Add($"{fileName}: {job}");
            }
        }

        Assert.AreNotEqual(0, building, "No job that checks the repository out and sets .NET up was found, so none was checked.");
        Assert.AreEqual(
            0, floating.Count,
            $"{string.Join(", ", floating)} checks the repository out and does not set .NET up from global.json alone, "
            + "so it builds with an SDK that can change under it overnight.");
    }

    /// <summary>
    /// Every action is used at a commit, with its version in a comment behind it. A tag can be
    /// moved, and then the action a workflow runs has changed with no diff here; in
    /// <c>release.yml</c> that is the job that can mint a token. The comment is what Dependabot
    /// reads to propose the next commit. A workflow of this repository that is called
    /// (<c>./.github/workflows/dotnet.yml</c>) is at the commit that calls it.
    /// </summary>
    [TestMethod(DisplayName = "Every action is used at a commit, with its version in a comment")]
    public void Every_action_is_used_at_a_commit()
    {
        var used = WorkflowFile.All()
            .SelectMany(fileName => File.ReadLines(Path.Combine(RepositoryLayout.Workflows, fileName))
                .Select((line, index) => (fileName, Number: index + 1, Uses: Regex.Match(line, @"^\s*(?:- )?uses:\s*(?<action>\S+)(?<rest>.*)$")))
                .Where(use => use.Uses.Success && !use.Uses.Groups["action"].Value.StartsWith("./", StringComparison.Ordinal)))
            .ToList();

        Assert.AreNotEqual(0, used.Count, "No action was found in any workflow, so none was read.");

        var floating = used
            .Where(use => !Regex.IsMatch(use.Uses.Groups["action"].Value, @"^[\w.-]+/[\w./-]+@[0-9a-f]{40}$")
                          || !Regex.IsMatch(use.Uses.Groups["rest"].Value, @"^\s+# v\d+(?:\.\d+)*\s*$"))
            .Select(use => $"{use.fileName}:{use.Number}: {use.Uses.Groups["action"].Value}{use.Uses.Groups["rest"].Value}")
            .ToList();

        Assert.AreEqual(
            0, floating.Count,
            "These actions are not used as `owner/name@<40 hex digits> # vX.Y.Z`. A tag or a branch can move under the "
            + "workflow, and without the comment Dependabot proposes nothing:\n" + string.Join("\n", floating));
    }

    [TestMethod(DisplayName = "The nightly run calls every lane on a schedule")]
    public void The_nightly_run_calls_every_lane_on_a_schedule()
    {
        var nightly = WorkflowFile.Load(NightlyWorkflow);

        Assert.IsTrue(Regex.IsMatch(nightly.Triggers, @"(?m)^  schedule:\s*\n\s*- cron:"), $"{NightlyWorkflow} has no schedule.");

        Assert.IsTrue(
            nightly.Jobs.Keys.Any(job => nightly.Key(job, "uses") == $"./.github/workflows/{BuildWorkflow}"),
            $"No job of {NightlyWorkflow} calls ./.github/workflows/{BuildWorkflow}, so the nightly run runs neither "
            + "the lanes nor their gate.");

        Assert.IsTrue(
            Regex.IsMatch(WorkflowFile.Load(BuildWorkflow).Triggers, @"(?m)^  workflow_call:"),
            $"{BuildWorkflow} has no `workflow_call` trigger, so {NightlyWorkflow} cannot call it.");
    }

    /// <summary>
    /// The report is the nightly run's gate: it has to see every part and run whatever they did,
    /// or a part that fails every night is reported by nobody.
    /// </summary>
    [TestMethod(DisplayName = "The nightly run reports a failure of any of its parts")]
    public void The_nightly_run_reports_a_failure_of_any_of_its_parts()
    {
        var nightly = WorkflowFile.Load(NightlyWorkflow);

        Assert.IsTrue(nightly.Jobs.ContainsKey(ReportJob), $"{NightlyWorkflow} has no `{ReportJob}` job.");

        var needs = nightly.Needs(ReportJob);
        var parts = nightly.Jobs.Keys.Where(job => job != ReportJob).ToList();
        var missing = parts.Where(job => !needs.Contains(job)).ToList();

        Assert.AreNotEqual(0, parts.Count, $"{NightlyWorkflow} has no job but `{ReportJob}`, so there is nothing to report on.");
        Assert.AreEqual(0, missing.Count, $"{string.Join(", ", missing)} is not in the `{ReportJob}` job's needs, so its failures are reported by nobody.");

        Assert.IsTrue(
            nightly.Key(ReportJob, "if") is "always()" or "${{ always() }}",
            $"The `{ReportJob}` job does not run `if: always()`, so it is skipped exactly when a part fails.");

        var script = nightly.Script(ReportJob);

        StringAssert.Contains(script, "toJSON(needs)", $"The `{ReportJob}` job does not read every result from `toJSON(needs)`.");
        StringAssert.Matches(script, new Regex(@"(?m)^\s*issues:\s*write\b"), $"The `{ReportJob}` job cannot open the issue it reports with.");
    }

    /// <summary>
    /// The report's script, run with the results a runner hands it and a <c>gh</c> that writes
    /// down what it is called with: every result but success opens the issue, or comments on the one
    /// that is open, and fails the run.
    /// </summary>
    [TestMethod(DisplayName = "The nightly report opens an issue for every result but success, and comments on an open one")]
    [DataRow("""{"main":{"result":"success"}}""", "", 0, "")]
    [DataRow("""{"main":{"result":"failure"}}""", "", 1, "issue create")]
    [DataRow("""{"main":{"result":"cancelled"}}""", "", 1, "issue create")]
    [DataRow("""{"main":{"result":"skipped"}}""", "", 1, "issue create")]
    [DataRow("""{"main":{"result":"failure"}}""", "7", 1, "issue comment 7")]
    public void The_nightly_report_opens_an_issue_for_every_result_but_success(string needs, string openIssue, int expected, string call)
    {
        var folder = Directory.CreateTempSubdirectory("schemakit-nightly-").FullName;

        try
        {
            // A `gh` of the test's own, defined ahead of the step's lines: `issue list` answers
            // with the open issue's number, every other call is written down.
            const string gh = """
                gh() { if [[ "$1 $2" == "issue list" ]]; then printf '%s' "$OPEN_ISSUE"; else echo "$@" >> "$GH_CALLS"; fi; }

                """;

            var calls = Path.Combine(folder, "calls.txt");
            var result = WorkflowFile.Load(NightlyWorkflow).RunStep(
                ReportJob, "Open or update the nightly failure issue", folder,
                new Dictionary<string, string>
                {
                    ["NEEDS"] = needs,
                    ["OPEN_ISSUE"] = openIssue,
                    ["GH_CALLS"] = calls,
                    ["RUN_URL"] = "https://example.invalid/run",
                },
                before: gh);

            var made = File.Exists(calls) ? File.ReadAllText(calls) : "";

            Assert.AreEqual(expected, result.ExitCode, $"needs = {needs}\n{result}");
            if (call.Length == 0)
                Assert.AreEqual("", made, "Every part succeeded, and the report called gh.");
            else
                StringAssert.StartsWith(made, call, $"needs = {needs}\n{result}");
        }
        finally
        {
            Directory.Delete(folder, recursive: true);
        }
    }

    /// <summary>
    /// Two lanes run on the newest EF Core and the newest Npgsql EF the packages say they take
    /// (#230, #276, #498): the newest release nuget.org lists within the range the kernel, or the
    /// PostgreSQL package, references it by. Every other lane runs on the floor.
    /// </summary>
    /// <remarks>
    /// <para>
    /// The steps are run, with our own project and a list of the test's in nuget.org's place that
    /// is made from the range the project states, so that a floor that moves moves the rows with
    /// it. The two packages get lists with different patches, so that one handed on as the other
    /// shows. What the steps put into the job's environment goes to the steps behind them, as a
    /// runner hands it on: <see cref="The_smoke_lane_hands_both_versions_to_the_scripts" /> and
    /// <see cref="The_offline_tests_run_on_the_versions_the_lane_found" />.
    /// </para>
    /// <para>
    /// The rows are what a reading of the list gets wrong without a sign: the tenth patch after
    /// the ninth, which text compares the other way; a prerelease of the next patch; the range's
    /// upper end, which the range leaves out, and its prereleases; a release below the floor.
    /// With nothing newer than the floor, the floor is the answer.
    /// </para>
    /// </remarks>
    [TestMethod(DisplayName = "A lane on the newest upstream releases takes the newest one in the packages' range")]
    [DataRow(SmokeLane, true)]
    [DataRow(SmokeLane, false)]
    [DataRow(TestLane, true)]
    [DataRow(TestLane, false)]
    public void A_lane_takes_the_newest_release_in_the_packages_range(string lane, bool newerThanTheFloor)
    {
        foreach (var upstream in new[] { EfCore, NpgsqlEf })
        {
            var (floor, ceiling) = Range(upstream);
            var newest = newerThanTheFloor ? floor with { Patch = floor.Patch + 10 } : floor;

            List<string> listed =
            [
                $"{floor.Major - 1}.0.11",
                $"{floor}-rc.2.26504.105",
                $"{floor}",
                $"{ceiling}-preview.1.27101.1",
                $"{ceiling}",
                $"{ceiling.Major}.{ceiling.Minor}.{ceiling.Patch + 1}",
            ];

            if (newerThanTheFloor)
                listed.InsertRange(3,
                [
                    $"{floor with { Patch = floor.Patch + 2 }}",
                    $"{floor with { Patch = floor.Patch + 9 }}",
                    $"{newest}",
                    $"{floor with { Patch = floor.Patch + 11 }}-preview.1.27001.1",
                ]);

            var found = Newest(lane, upstream, listed);

            Assert.AreEqual(0, found.Result.ExitCode, found.Result.ToString());
            Assert.AreEqual(
                $"https://api.nuget.org/v3-flatcontainer/{upstream.Package.ToLowerInvariant()}/index.json", found.Asked,
                $"The step '{upstream.Step}' of `{lane}` does not ask nuget.org for the versions of {upstream.Package}, the package {upstream.Project} references.");
            Assert.AreEqual(
                newest.ToString(), found.Environment.GetValueOrDefault(upstream.Variable(lane)),
                $"Of {string.Join(", ", listed)}, the newest release in [{floor}, {ceiling}) is {newest}, and `{lane}` takes it in {upstream.Variable(lane)}.\n{found.Result}");
            StringAssert.Contains(found.Summary, $"`{newest}`", $"The summary of `{lane}` does not say which release of {upstream.Package} was taken.");
            Assert.AreEqual(
                !newerThanTheFloor, found.Summary.Contains("runs on the floor", StringComparison.Ordinal),
                $"The summary says of the floor {floor} and the release {newest}: {found.Summary}");
        }
    }

    [TestMethod(DisplayName = "A lane on the newest upstream releases fails when nuget.org lists none in the range")]
    [DataRow(SmokeLane)]
    [DataRow(TestLane)]
    public void A_lane_fails_with_no_release_in_the_range(string lane)
    {
        foreach (var upstream in new[] { EfCore, NpgsqlEf })
        {
            var (floor, ceiling) = Range(upstream);
            var none = Newest(lane, upstream, [$"{floor.Major - 1}.0.11", $"{floor}-rc.2.26504.105", $"{ceiling}"]);

            Assert.AreEqual(1, none.Result.ExitCode, $"nuget.org listed no release in [{floor}, {ceiling}), and the step '{upstream.Step}' of `{lane}` went on:\n{none.Result}");
            Assert.AreEqual(0, none.Environment.Count, $"A version was handed on with no release in the range:\n{none.Result}");
        }
    }

    [TestMethod(DisplayName = "The smoke lane hands both versions to the scripts that take them")]
    public void The_smoke_lane_hands_both_versions_to_the_scripts()
    {
        var environment = Found(SmokeLane);

        foreach (var (step, script, takes) in SmokeTests)
        {
            var (smoke, given) = Smoke(step, script, takes, environment, "exit 0");

            Assert.AreEqual(0, smoke.ExitCode, smoke.ToString());
            CollectionAssert.AreEqual(
                new[] { string.Join(' ', takes.Select(upstream => environment[upstream.SmokeVariable])) }, given,
                $"The step '{step}' of `{SmokeLane}` did not run {script} once with {string.Join(" and ", takes.Select(upstream => upstream.SmokeVariable))} "
                + $"at the versions the steps before it found:\n{smoke}");
        }
    }

    /// <summary>
    /// The lane fails where it could go on as another lane: with either version not handed to a
    /// smoke test that takes it, which would then run on the floor under this lane's name, and with
    /// a smoke test that fails.
    /// </summary>
    [TestMethod(DisplayName = "The smoke lane fails without a version, and when a smoke test fails")]
    public void The_smoke_lane_fails_without_a_version_and_when_a_smoke_test_fails()
    {
        var environment = Found(SmokeLane);

        foreach (var (step, script, takes) in SmokeTests)
        {
            foreach (var missing in takes)
            {
                var (without, given) = Smoke(
                    step, script, takes, environment.Where(pair => pair.Key != missing.SmokeVariable).ToDictionary(), "exit 0");

                Assert.AreEqual(1, without.ExitCode, $"The step '{step}' of `{SmokeLane}` ran without {missing.SmokeVariable}:\n{without}");
                Assert.AreEqual(0, given.Count, $"{script} was run although {missing.SmokeVariable} was not handed to it:\n{without}");
            }

            var (failing, ran) = Smoke(step, script, takes, environment, "exit 1");

            Assert.AreEqual(1, ran.Count, $"The step '{step}' did not run {script} once:\n{failing}");
            Assert.AreNotEqual(0, failing.ExitCode, $"{script} failed, and the step '{step}' went on:\n{failing}");
        }
    }

    /// <summary>
    /// The offline tests' step (#498), with a <c>dotnet</c> of the test's whose build writes the
    /// <c>deps.json</c> a build on the given versions leaves. Which projects the lane runs is
    /// <see cref="TestLaneConventionTests" />'s to hold.
    /// </summary>
    [TestMethod(DisplayName = "The offline tests run on the versions the lane found")]
    public void The_offline_tests_run_on_the_versions_the_lane_found()
    {
        var environment = Found(TestLane);
        var ran = Tests(environment, environment[EfCore.TestVariable], environment[EfCore.TestVariable], environment[NpgsqlEf.TestVariable]);

        Assert.AreEqual(0, ran.Result.ExitCode, ran.Result.ToString());
        Assert.AreNotEqual(0, ran.Tested.Count, $"The step ran no test:\n{ran.Result}");
        StringAssert.Contains(
            ran.Summary, $"| {environment[EfCore.TestVariable]} | {environment[NpgsqlEf.TestVariable]} |",
            "The lane's summary does not say which versions the built tests are on.");
    }

    /// <summary>
    /// Each way to be green on the floor: a version that is not in the environment, a build that
    /// did not take it, whole or in one of EF Core's packages, and tests that fail or do not run.
    /// </summary>
    [TestMethod(DisplayName = "The offline tests' lane fails for a version that was not handed on, and for tests that fail or do not run")]
    public void The_offline_tests_lane_fails_on_other_versions_than_it_found()
    {
        var environment = Found(TestLane);
        var ef = environment[EfCore.TestVariable];
        var npgsql = environment[NpgsqlEf.TestVariable];
        var floor = Range(EfCore).Floor.ToString();

        foreach (var missing in new[] { EfCore.TestVariable, NpgsqlEf.TestVariable })
        {
            var without = Tests(environment.Where(pair => pair.Key != missing).ToDictionary(), ef, ef, npgsql);

            Assert.AreEqual(1, without.Result.ExitCode, $"`{TestLane}` ran without {missing}:\n{without.Result}");
            Assert.AreEqual(0, without.Tested.Count, $"Tests ran although {missing} was not handed on:\n{without.Result}");
        }

        foreach (var (what, built) in new[]
                 {
                     ("EF Core on the floor", Tests(environment, floor, floor, npgsql)),
                     ("the SQL Server provider alone on the floor", Tests(environment, ef, floor, npgsql)),
                     ("no EF Core", Tests(environment, "", "", npgsql)),
                     ("Npgsql EF on its floor", Tests(environment, ef, ef, Range(NpgsqlEf).Floor.ToString())),
                 })
        {
            Assert.AreEqual(1, built.Result.ExitCode, $"The tests were built with {what}, and `{TestLane}` went on:\n{built.Result}");
            StringAssert.Contains(built.Result.Output, "::error::", $"Built with {what}, the step failed without saying why:\n{built.Result}");
            Assert.AreEqual(0, built.Tested.Count, $"Tests ran on a build with {what}:\n{built.Result}");
        }

        var failing = Tests(environment, ef, ef, npgsql, "Failed!  - Failed:     1, Passed:     2", status: 1);
        Assert.AreNotEqual(0, failing.Result.ExitCode, $"A test failed, and `{TestLane}` went on:\n{failing.Result}");

        var none = Tests(environment, ef, ef, npgsql, "No test matches the given testcase filter");
        Assert.AreNotEqual(0, none.Result.ExitCode, $"No test ran, and `{TestLane}` went on:\n{none.Result}");
    }

    /// <summary>
    /// What each test project references, as MSBuild evaluates it: the floor without a version from
    /// outside, as a plain <c>dotnet test</c> has it, and the version with one. The packages under
    /// <c>src/</c> keep their range either way.
    /// </summary>
    [TestMethod(DisplayName = "The test projects reference the floor, and the versions given from outside where there are some")]
    public void The_test_projects_reference_the_floor_and_the_versions_given_from_outside()
    {
        var versions = new Dictionary<string, string> { [EfCore.TestVariable] = "11.98.76", [NpgsqlEf.TestVariable] = "11.87.65" };
        var floors = new Dictionary<string, string>
        {
            [EfCore.TestVariable] = Range(EfCore).Floor.ToString(),
            [NpgsqlEf.TestVariable] = Range(NpgsqlEf).Floor.ToString(),
        };
        var seen = new HashSet<string>(StringComparer.Ordinal);

        // Evaluated side by side: each is an MSBuild of its own.
        var evaluated = TestLaneConventionTests.TestProjects()
            .SelectMany(project => new[] { (project, Given: NoVersions, Expected: floors), (project, Given: versions, Expected: versions) })
            .AsParallel()
            .SelectMany(row => References(row.project, row.Given).Select(reference => (row.project, row.Expected, reference.Package, reference.Version)))
            .ToList();

        foreach (var (project, expected, package, version) in evaluated)
        {
            var variable = package == NpgsqlEf.Package ? NpgsqlEf.TestVariable
                : package.StartsWith("Microsoft.EntityFrameworkCore", StringComparison.Ordinal) ? EfCore.TestVariable
                : null;

            if (variable is null) continue;

            seen.Add(variable);
            Assert.AreEqual(
                expected[variable], version,
                expected == floors
                    ? $"{project} references {package} at {version}, and the packages' floor is {expected[variable]}."
                    : $"{project} references {package} at {version} with {variable}={expected[variable]}: test/Directory.Build.targets does not raise it.");
        }

        Assert.AreEqual(2, seen.Count, "The test projects reference EF Core and Npgsql EF, and of the two variables these were met: " + string.Join(", ", seen));

        foreach (var upstream in new[] { EfCore, NpgsqlEf })
            Assert.AreEqual(
                References(upstream.Project, NoVersions).Single(reference => reference.Package == upstream.Package),
                References(upstream.Project, versions).Single(reference => reference.Package == upstream.Package),
                $"{upstream.Project} takes a version meant for the tests, and the package it packs would state it.");
    }

    /// <summary>The build workflow, once it is known to have the lane: without it there is no step to run.</summary>
    private static WorkflowFile With(string lane)
    {
        var build = WorkflowFile.Load(BuildWorkflow);

        Assert.IsTrue(
            build.Jobs.ContainsKey(lane),
            $"{BuildWorkflow} has no `{lane}` job, so no lane "
            + (lane == SmokeLane ? "has the consumer" : "runs the offline tests") + " on newer upstream releases than the packages' floor.");

        return build;
    }

    private readonly record struct Release(int Major, int Minor, int Patch)
    {
        public static Release Parse(string text)
            => text.Split('.').Select(int.Parse).ToArray() is [var major, var minor, var patch]
                ? new Release(major, minor, patch)
                : throw new FormatException($"'{text}' is no release x.y.z.");

        public override string ToString() => $"{Major}.{Minor}.{Patch}";
    }

    /// <summary>The package references of a project as MSBuild evaluates it, with the given variables in its environment.</summary>
    private static List<(string Package, string Version)> References(string project, IReadOnlyDictionary<string, string> environment)
    {
        var result = Bash.Run(
            "dotnet msbuild \"$PROJECT\" -getItem:PackageReference", RepositoryLayout.Root,
            new Dictionary<string, string>(environment) { ["PROJECT"] = project, ["DOTNET_NOLOGO"] = "true" }, pipefail: true);

        Assert.AreEqual(0, result.ExitCode, $"MSBuild could not evaluate {project}:\n{result}");

        using var document = JsonDocument.Parse(result.Output);
        return [.. document.RootElement.GetProperty("Items").GetProperty("PackageReference").EnumerateArray()
            .Select(item => (item.GetProperty("Identity").GetString()!, item.GetProperty("Version").GetString()!))];
    }

    /// <summary>
    /// The range one of our projects references an upstream package by: asked by the test itself,
    /// so that what the step answers is compared with the project and not with a version written
    /// here.
    /// </summary>
    private static (Release Floor, Release Ceiling) Range(Upstream upstream)
        => Ranges.GetOrAdd(upstream, Evaluate);

    // Asked of MSBuild once: every row needs both.
    private static readonly ConcurrentDictionary<Upstream, (Release Floor, Release Ceiling)> Ranges = new();

    private static (Release Floor, Release Ceiling) Evaluate(Upstream upstream)
    {
        var version = References(upstream.Project, NoVersions).Single(reference => reference.Package == upstream.Package).Version;
        var range = Regex.Match(version, @"^\[(?<floor>\d+\.\d+\.\d+), ?(?<ceiling>\d+\.\d+\.\d+)\)$");

        Assert.IsTrue(range.Success, $"{upstream.Project} references {upstream.Package} as '{version}', which is no range [floor, ceiling) of two releases.");

        return (Release.Parse(range.Groups["floor"].Value), Release.Parse(range.Groups["ceiling"].Value));
    }

    /// <summary>
    /// What a lane's two steps leave in the job's environment, with a release of each package
    /// above its floor and not the same patch of the two.
    /// </summary>
    private static Dictionary<string, string> Found(string lane)
    {
        var environment = new Dictionary<string, string>(StringComparer.Ordinal);

        foreach (var (upstream, patches) in new[] { (EfCore, 4), (NpgsqlEf, 3) })
        {
            var floor = Range(upstream).Floor;
            var found = Newest(lane, upstream, [$"{floor}", $"{floor with { Patch = floor.Patch + patches }}"]);

            Assert.AreEqual(0, found.Result.ExitCode, found.Result.ToString());
            foreach (var (name, value) in found.Environment)
                environment.Add(name, value);
        }

        return environment;
    }

    private sealed record NewestRelease(Bash.Result Result, Dictionary<string, string> Environment, string Asked, string Summary);

    /// <summary>
    /// Runs the step of a lane that finds the newest release of a package, in the checkout, since
    /// it evaluates our project, with a <c>curl</c> that answers with the given versions as
    /// nuget.org's list and writes down the address it was asked for. What the step put into the
    /// job's environment comes back as a runner would hand it to the next step.
    /// </summary>
    private static NewestRelease Newest(string lane, Upstream upstream, IEnumerable<string> listed)
    {
        var folder = Directory.CreateTempSubdirectory("schemakit-newest-").FullName;

        try
        {
            var index = Path.Combine(folder, "index.json");
            var asked = Path.Combine(folder, "asked.txt");
            var environment = Path.Combine(folder, "github.env");
            var summary = Path.Combine(folder, "summary.md");

            File.WriteAllText(index, JsonSerializer.Serialize(new { versions = listed }));
            File.WriteAllText(environment, "");

            // The address is the last argument, behind curl's options. Exported, since the step
            // calls a script, which is a shell of its own.
            const string curl = "curl() { printf '%s' \"${@: -1}\" >> \"$ASKED\"; cat \"$INDEX\"; }\nexport -f curl\n";

            var result = With(lane).RunStep(
                lane, upstream.Step, RepositoryLayout.Root,
                new Dictionary<string, string>
                {
                    ["INDEX"] = index,
                    ["ASKED"] = asked,
                    ["GITHUB_ENV"] = environment,
                    ["GITHUB_STEP_SUMMARY"] = summary,
                    ["DOTNET_NOLOGO"] = "true",
                },
                before: curl);

            return new NewestRelease(
                result,
                File.ReadAllLines(environment).Select(line => line.Split('=', 2)).ToDictionary(pair => pair[0], pair => pair[1], StringComparer.Ordinal),
                File.Exists(asked) ? File.ReadAllText(asked) : "",
                File.Exists(summary) ? File.ReadAllText(summary) : "");
        }
        finally
        {
            Directory.Delete(folder, recursive: true);
        }
    }

    /// <summary>
    /// Runs one of the smoke lane's tests in a folder with a script of the test's in the place of
    /// the one the step is to run, which writes down the versions it was given and then does what
    /// the test says. A step that runs another script finds none there and fails.
    /// </summary>
    private static (Bash.Result Result, List<string> Given) Smoke(
        string step, string scriptPath, Upstream[] takes, IReadOnlyDictionary<string, string> environment, string then)
    {
        var folder = Directory.CreateTempSubdirectory("schemakit-newest-").FullName;

        try
        {
            var script = Path.Combine(folder, scriptPath);
            Directory.CreateDirectory(Path.GetDirectoryName(script)!);
            var given = Path.Combine(folder, "given.txt");
            var versions = string.Join(' ', takes.Select(upstream => $"${{{upstream.SmokeVariable}:-}}"));

            File.WriteAllText(script, string.Join("\n", "#!/usr/bin/env bash", $"echo \"{versions}\" >> \"$GIVEN\"", then, ""));
            Assert.AreEqual(0, Bash.Run("chmod +x \"$SCRIPT\"", folder, new Dictionary<string, string> { ["SCRIPT"] = script }, pipefail: true).ExitCode);

            var result = With(SmokeLane).RunStep(
                SmokeLane, step, folder,
                new Dictionary<string, string>(environment)
                {
                    ["GIVEN"] = given,
                    ["RUNNER_TEMP"] = Directory.CreateDirectory(Path.Combine(folder, "runner-temp")).FullName,
                    ["GITHUB_STEP_SUMMARY"] = Path.Combine(folder, "summary.md"),
                });

            return (result, File.Exists(given) ? [.. File.ReadAllLines(given)] : []);
        }
        finally
        {
            Directory.Delete(folder, recursive: true);
        }
    }

    /// <summary>
    /// Runs the offline tests' step in a folder with a <c>dotnet</c> of the test's: a build
    /// leaves the <c>deps.json</c> of a build on the given versions, an empty one for a package that
    /// is not there, and a test run says and returns what the test gives.
    /// </summary>
    private static (Bash.Result Result, List<string> Tested, string Summary) Tests(
        IReadOnlyDictionary<string, string> environment, string ef, string sqlServer, string npgsql,
        string says = "Passed!  - Failed:     0, Passed:     1", int status = 0)
    {
        var folder = Directory.CreateTempSubdirectory("schemakit-newest-").FullName;

        try
        {
            var tested = Path.Combine(folder, "tested.txt");
            var summary = Path.Combine(folder, "summary.md");

            var result = With(TestLane).RunStep(
                TestLane, "Test", folder,
                new Dictionary<string, string>(environment)
                {
                    ["PROJECTS"] = "CodoMetis.EFCore.SchemaKit.Tests",
                    ["BUILT_EF"] = ef,
                    ["BUILT_SQLSERVER"] = sqlServer,
                    ["BUILT_NPGSQL"] = npgsql,
                    ["TESTED"] = tested,
                    ["SAYS"] = says,
                    ["STATUS"] = status.ToString(),
                    ["GITHUB_STEP_SUMMARY"] = summary,
                },
                before: TestLaneConventionTests.BuildingDotnet);

            return (result, File.Exists(tested) ? [.. File.ReadAllLines(tested)] : [], File.Exists(summary) ? File.ReadAllText(summary) : "");
        }
        finally
        {
            Directory.Delete(folder, recursive: true);
        }
    }
}
