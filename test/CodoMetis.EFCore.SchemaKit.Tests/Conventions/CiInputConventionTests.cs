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

    /// <summary>The lane that runs the consumer smoke test on the newest EF Core the packages take.</summary>
    private const string NewestEfJob = "smoke-newest-ef";

    private const string NewestEfStep = "Newest EF Core the packages take";

    /// <summary>
    /// The lane's smoke tests, each step with the script it runs (#418): the PostgreSQL package's
    /// and the SQL Server package's, each on the version the step before them found.
    /// </summary>
    private static readonly (string Step, string Script)[] NewestEfSmokeTests =
    [
        ("Smoke test (PostgreSQL)", "test/ConsumerSmokeTest/run.sh"),
        ("Smoke test (SQL Server)", "test/ConsumerSmokeTest/SqlServer/run.sh"),
    ];

    /// <summary>The package the kernel references EF Core by.</summary>
    private const string EfPackage = "Microsoft.EntityFrameworkCore.Relational";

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
    /// A lane runs the consumer smoke test with the consumer on the newest EF Core the packages
    /// say they take (#230): the newest release nuget.org lists within the range the kernel
    /// references EF Core by. Every other lane runs on the floor.
    /// </summary>
    /// <remarks>
    /// <para>
    /// Both steps are run. The first with the kernel's own project, and a list of the test's in
    /// nuget.org's place that is made from the range the project states, so that a floor that
    /// moves moves the rows with it. The second with what the first put into the job's
    /// environment, as a runner hands it on, for each smoke test of the lane, PostgreSQL's and SQL
    /// Server's (#418), with a script in its <c>run.sh</c>'s place that says which version it was
    /// given.
    /// </para>
    /// <para>
    /// The rows are what a reading of the list gets wrong without a sign: the tenth patch after
    /// the ninth, which text compares the other way; a prerelease of the next patch; the range's
    /// upper end, which the range leaves out, and its prereleases; a release below the floor.
    /// With nothing newer than the floor, the floor is the answer.
    /// </para>
    /// </remarks>
    [TestMethod(DisplayName = "A lane runs the consumer smoke test on the newest EF Core release in the packages' range")]
    [DataRow(true)]
    [DataRow(false)]
    public void A_lane_runs_the_consumer_smoke_test_on_the_newest_ef_core_in_the_packages_range(bool newerThanTheFloor)
    {
        var (floor, ceiling) = EfRange();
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

        var (resolved, environment, asked) = NewestEf(listed);

        Assert.AreEqual(0, resolved.ExitCode, resolved.ToString());
        Assert.AreEqual(
            $"https://api.nuget.org/v3-flatcontainer/{EfPackage.ToLowerInvariant()}/index.json", asked,
            $"The step '{NewestEfStep}' does not ask nuget.org for the versions of {EfPackage}, the package the kernel references.");
        Assert.AreEqual(
            newest.ToString(), environment.GetValueOrDefault("SMOKE_EF_VERSION"),
            $"Of {string.Join(", ", listed)}, the newest release in [{floor}, {ceiling}) is {newest}.\n{resolved}");

        foreach (var (step, script) in NewestEfSmokeTests)
        {
            var (smoke, given) = Smoke(step, script, environment, "exit 0");

            Assert.AreEqual(0, smoke.ExitCode, smoke.ToString());
            CollectionAssert.AreEqual(
                new[] { newest.ToString() }, given,
                $"The step '{step}' of `{NewestEfJob}` did not run {script} once with SMOKE_EF_VERSION={newest}, the version the step before it found:\n{smoke}");
        }
    }

    /// <summary>
    /// The lane fails where it could go on as another lane: with no release in the range, with no
    /// version handed to the smoke test, which would then run on the floor under this lane's name,
    /// and with a smoke test that fails.
    /// </summary>
    [TestMethod(DisplayName = "The newest EF Core lane fails without a version, and when the smoke test fails")]
    public void The_newest_ef_core_lane_fails_without_a_version_and_when_the_smoke_test_fails()
    {
        var (floor, ceiling) = EfRange();

        var (none, environment, _) = NewestEf([$"{floor.Major - 1}.0.11", $"{floor}-rc.2.26504.105", $"{ceiling}"]);

        Assert.AreEqual(1, none.ExitCode, $"nuget.org listed no release in [{floor}, {ceiling}), and the step '{NewestEfStep}' went on:\n{none}");
        Assert.IsFalse(environment.ContainsKey("SMOKE_EF_VERSION"), $"A version was handed on with no release in the range:\n{none}");

        foreach (var (step, script) in NewestEfSmokeTests)
        {
            var (without, given) = Smoke(step, script, new Dictionary<string, string>(), "exit 0");

            Assert.AreEqual(1, without.ExitCode, $"The step '{step}' of `{NewestEfJob}` ran without a version:\n{without}");
            Assert.AreEqual(0, given.Count, $"{script} was run although no version was handed to it:\n{without}");

            var (failing, ran) = Smoke(step, script, new Dictionary<string, string> { ["SMOKE_EF_VERSION"] = floor.ToString() }, "exit 1");

            Assert.AreEqual(1, ran.Count, $"The step '{step}' did not run {script} once:\n{failing}");
            Assert.AreNotEqual(0, failing.ExitCode, $"{script} failed, and the step '{step}' went on:\n{failing}");
        }
    }

    /// <summary>The build workflow, once it is known to have the lane: without it there is no step to run.</summary>
    private static WorkflowFile WithTheNewestEfLane()
    {
        var build = WorkflowFile.Load(BuildWorkflow);

        Assert.IsTrue(
            build.Jobs.ContainsKey(NewestEfJob),
            $"{BuildWorkflow} has no `{NewestEfJob}` job, so no lane has the consumer on a newer EF Core than the packages' floor.");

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

    /// <summary>
    /// The range the kernel references EF Core by, as MSBuild evaluates the project: asked by the
    /// test itself, so that what the step answers is compared with the project and not with a
    /// version written here.
    /// </summary>
    private static (Release Floor, Release Ceiling) EfRange()
    {
        var result = Bash.Run(
            "dotnet msbuild src/CodoMetis.EFCore.SchemaKit/CodoMetis.EFCore.SchemaKit.csproj -getItem:PackageReference", RepositoryLayout.Root,
            new Dictionary<string, string> { ["DOTNET_NOLOGO"] = "true" }, pipefail: true);

        Assert.AreEqual(0, result.ExitCode, $"MSBuild could not evaluate the kernel's project:\n{result}");

        using var document = JsonDocument.Parse(result.Output);
        var version = document.RootElement.GetProperty("Items").GetProperty("PackageReference").EnumerateArray()
            .Single(item => item.GetProperty("Identity").GetString() == EfPackage)
            .GetProperty("Version").GetString()!;
        var range = Regex.Match(version, @"^\[(?<floor>\d+\.\d+\.\d+), ?(?<ceiling>\d+\.\d+\.\d+)\)$");

        Assert.IsTrue(range.Success, $"The kernel references {EfPackage} as '{version}', which is no range [floor, ceiling) of two releases.");

        return (Release.Parse(range.Groups["floor"].Value), Release.Parse(range.Groups["ceiling"].Value));
    }

    /// <summary>
    /// Runs the step that finds the newest EF Core, in the checkout, since it evaluates the
    /// kernel's project, with a <c>curl</c> that answers with the given versions as nuget.org's
    /// list and writes down the address it was asked for. What the step put into the job's
    /// environment comes back as a runner would hand it to the next step.
    /// </summary>
    private static (Bash.Result Result, Dictionary<string, string> Environment, string Asked) NewestEf(IEnumerable<string> listed)
    {
        var folder = Directory.CreateTempSubdirectory("schemakit-newest-ef-").FullName;

        try
        {
            var index = Path.Combine(folder, "index.json");
            var asked = Path.Combine(folder, "asked.txt");
            var environment = Path.Combine(folder, "github.env");

            File.WriteAllText(index, JsonSerializer.Serialize(new { versions = listed }));
            File.WriteAllText(environment, "");

            // The address is the last argument, behind curl's options.
            const string curl = "curl() { printf '%s' \"${@: -1}\" >> \"$ASKED\"; cat \"$INDEX\"; }\n";

            var result = WithTheNewestEfLane().RunStep(
                NewestEfJob, NewestEfStep, RepositoryLayout.Root,
                new Dictionary<string, string>
                {
                    ["INDEX"] = index,
                    ["ASKED"] = asked,
                    ["GITHUB_ENV"] = environment,
                    ["GITHUB_STEP_SUMMARY"] = Path.Combine(folder, "summary.md"),
                    ["DOTNET_NOLOGO"] = "true",
                },
                before: curl);

            return (
                result,
                File.ReadAllLines(environment).Select(line => line.Split('=', 2)).ToDictionary(pair => pair[0], pair => pair[1], StringComparer.Ordinal),
                File.Exists(asked) ? File.ReadAllText(asked) : "");
        }
        finally
        {
            Directory.Delete(folder, recursive: true);
        }
    }

    /// <summary>
    /// Runs one of the lane's smoke tests in a folder with a script of the test's in the place of
    /// the one the step is to run, which writes down the EF Core version it was given and then
    /// does what the test says. A step that runs another script finds none there and fails.
    /// </summary>
    private static (Bash.Result Result, List<string> Given) Smoke(
        string step, string scriptPath, IReadOnlyDictionary<string, string> environment, string then)
    {
        var folder = Directory.CreateTempSubdirectory("schemakit-newest-ef-").FullName;

        try
        {
            var script = Path.Combine(folder, scriptPath);
            Directory.CreateDirectory(Path.GetDirectoryName(script)!);
            var given = Path.Combine(folder, "given.txt");

            File.WriteAllText(script, string.Join("\n", "#!/usr/bin/env bash", "echo \"${SMOKE_EF_VERSION:-}\" >> \"$GIVEN\"", then, ""));
            Assert.AreEqual(0, Bash.Run("chmod +x \"$SCRIPT\"", folder, new Dictionary<string, string> { ["SCRIPT"] = script }, pipefail: true).ExitCode);

            var result = WithTheNewestEfLane().RunStep(
                NewestEfJob, step, folder,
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
}
