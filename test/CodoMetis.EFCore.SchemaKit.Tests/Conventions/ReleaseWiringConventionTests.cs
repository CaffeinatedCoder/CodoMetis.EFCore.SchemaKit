using System.Collections.Concurrent;
using System.Text.Json;
using System.Text.RegularExpressions;
using CodoMetis.EFCore.SchemaKit.Tests.Harness;

namespace CodoMetis.EFCore.SchemaKit.Tests.Conventions;

/// <summary>
/// The parts of the release path that fail without a word, or on the day of the release and no
/// earlier. Ported from <c>EFCore.ComplexIndexes</c>.
/// </summary>
/// <remarks>
/// <para>
/// Trusted Publishing matches three names, the workflow's <em>file name</em>, the environment and
/// the repository, and none of them is in the build. Rename the workflow or the environment and
/// nothing here breaks: the next tag fails to publish, with an authentication error that does not
/// mention the rename. The split into jobs is the same kind of thing: nothing stops a later edit
/// from handing the unattended <c>verify</c> job an <c>id-token</c>, or one job both the token and
/// write access to the repository, and the workflow would go on passing.
/// </para>
/// <para>
/// Where a rule is about what a step does, the step's own lines are run
/// (<see cref="WorkflowFile.Run" />): the tag check, the release's notes, the SBOMs. A release is
/// the maintainer's to trigger, so nothing else runs them before the day they are needed.
/// </para>
/// </remarks>
[TestClass]
public sealed class ReleaseWiringConventionTests
{
    /// <summary>The workflow file name the trusted-publishing policy on nuget.org names.</summary>
    private const string ReleaseWorkflow = "release.yml";

    /// <summary>The build workflow, which the release workflow calls for its lanes.</summary>
    private const string BuildWorkflow = "dotnet.yml";

    /// <summary>The environment the policy expects, which is also the approval.</summary>
    private const string PublishEnvironment = "nuget";

    private const string VerifyJob = "verify";

    /// <summary>The one job that may mint an OIDC token.</summary>
    private const string PublishJob = "publish";

    /// <summary>The one job that may write to the repository.</summary>
    private const string ReleaseJob = "release";

    private const string Repository = "https://github.com/CaffeinatedCoder/CodoMetis.EFCore.SchemaKit";

    /// <summary>The step of <c>verify</c> that runs the consumer smoke test on what was packed.</summary>
    private const string SmokeStep = "Smoke test of the packed folder";

    /// <summary>The step of <c>verify</c> that starts the SQL Server the SQL Server package's smoke test is judged by.</summary>
    private const string StartSqlServerStep = "Start SQL Server";

    /// <summary>The PostgreSQL package's consumer smoke test, from the repository's root.</summary>
    private const string PostgresScript = "test/ConsumerSmokeTest/run.sh";

    /// <summary>The SQL Server package's consumer smoke test, from the repository's root.</summary>
    private const string SqlServerScript = "test/ConsumerSmokeTest/SqlServer/run.sh";

    // The functions that, in a job's `if:`, take the place of the implicit success() of its needs.
    private static readonly Regex StatusFunction = new(@"\b(always|failure|cancelled)\s*\(\s*\)", RegexOptions.Compiled);

    // A YAML key at any indentation, and not the word in a comment: verify's comment says
    // "id-token" to explain why it asks for none.
    private static readonly Regex IdTokenKey = new(@"(?m)^\s*id-token\s*:", RegexOptions.Compiled);

    private static WorkflowFile Release => WorkflowFile.Load(ReleaseWorkflow);

    [TestMethod(DisplayName = "The release workflow is at the file name the trusted-publishing policy names")]
    public void The_release_workflow_is_at_the_policys_file_name()
    {
        Assert.IsTrue(
            File.Exists(Path.Combine(RepositoryLayout.Workflows, ReleaseWorkflow)),
            $"No .github/workflows/{ReleaseWorkflow}. The policy on nuget.org names the workflow by its file name, so a "
            + "renamed or moved file stops publishing, with an authentication error that does not mention the rename.");
    }

    [TestMethod(DisplayName = "The publish job waits for the environment the policy expects")]
    public void The_publish_job_waits_for_the_policys_environment()
    {
        var release = Release;

        Assert.IsTrue(release.Jobs.ContainsKey(PublishJob), $"{ReleaseWorkflow} has no `{PublishJob}` job.");

        Assert.AreEqual(
            PublishEnvironment, release.Key(PublishJob, "environment"),
            $"The `{PublishJob}` job does not run in the '{PublishEnvironment}' environment. The OIDC token carries the "
            + "environment as a claim, so the policy does not match a token without it; and the environment is the approval.");
    }

    /// <summary>
    /// The split exists so that a reviewer is asked only after everything else has passed, and so
    /// that nothing that runs unattended can mint a token that publishes.
    /// </summary>
    [TestMethod(DisplayName = "Only the publish job may mint an OIDC token")]
    public void Only_the_publish_job_may_mint_an_oidc_token()
    {
        var release = Release;

        Assert.IsTrue(
            release.Jobs.TryGetValue(PublishJob, out var publish) && Regex.IsMatch(publish, @"(?m)^\s*id-token\s*:\s*write\b"),
            $"The `{PublishJob}` job does not ask for id-token: write, so the OIDC login cannot work.");

        var others = release.Jobs.Where(job => job.Key != PublishJob && IdTokenKey.IsMatch(job.Value)).Select(job => job.Key).ToList();

        Assert.AreEqual(
            0, others.Count,
            $"{string.Join(", ", others)} asks for an id-token permission. Only `{PublishJob}` may: every other job runs "
            + "unattended or with write access, and none of them may be able to mint a token that publishes.");

        Assert.IsFalse(
            IdTokenKey.IsMatch(release.Triggers),
            $"{ReleaseWorkflow} asks for an id-token permission for the whole workflow, which gives it to every job.");
    }

    /// <summary>
    /// The token and the write access to the repository are in two jobs on purpose: a step that
    /// went wrong in the job that publishes cannot rewrite the repository, and one in the job that
    /// creates the release cannot publish.
    /// </summary>
    [TestMethod(DisplayName = "The workflow's only write permissions are publish's token and release's contents")]
    public void The_only_write_permissions_are_the_token_and_the_release()
    {
        var release = Release;

        var granted = release.WritePermissions().ToList();

        CollectionAssert.AreEqual(
            new[] { $"{PublishJob}: id-token", $"{ReleaseJob}: contents" }, granted,
            $"{ReleaseWorkflow} grants write as: {string.Join("; ", granted)}. `{PublishJob}` holds the token and nothing "
            + $"else, `{ReleaseJob}` writes the release and holds no token, and every other job reads.");

        StringAssert.Matches(
            release.Triggers, new Regex(@"(?m)^permissions:\s*\n  contents:\s*read\s*$"),
            $"{ReleaseWorkflow}'s own permissions are not `contents: read`, so a job that states none gets the repository's default.");
    }

    /// <summary>
    /// No other workflow writes anything but the issue the nightly run reports with. The build
    /// workflow is what a pull request from a fork runs, and what <c>release.yml</c> and
    /// <c>nightly.yml</c> call; a write permission there is one every caller hands on.
    /// </summary>
    [TestMethod(DisplayName = "No other workflow can write, but the nightly run its issue")]
    public void No_other_workflow_can_write_but_the_nightly_its_issue()
    {
        var others = WorkflowFile.All().Where(fileName => fileName != ReleaseWorkflow).ToList();

        Assert.AreNotEqual(0, others.Count, "No workflow but the release's was found, so none was read.");

        foreach (var fileName in others)
        {
            var workflow = WorkflowFile.Load(fileName);
            string[] expected = fileName == "nightly.yml" ? ["report: issues"] : [];

            CollectionAssert.AreEqual(
                expected, workflow.WritePermissions().ToList(),
                $"{fileName} grants write as: {string.Join("; ", workflow.WritePermissions())}. It may write "
                + (expected.Length == 0 ? "nothing." : $"{string.Join("; ", expected)}, and nothing else."));

            StringAssert.Matches(
                workflow.Triggers, new Regex(@"(?m)^permissions:\s*\n  contents:\s*read\s*$"),
                $"{fileName}'s own permissions are not `contents: read`, so a job that states none gets the repository's default.");
        }
    }

    /// <summary>
    /// <c>publish</c> runs only after every lane of <c>dotnet.yml</c> passed on the tagged commit.
    /// </summary>
    /// <remarks>
    /// A job calls <c>dotnet.yml</c>, whose <c>CI</c> gate fails on any lane that did not succeed
    /// (<see cref="WorkflowGateConventionTests" />), and <c>publish</c> depends on that job through
    /// <c>needs</c>. A status function in an <c>if:</c> on that path (<c>always()</c>,
    /// <c>failure()</c>, <c>cancelled()</c>) would take the place of the implicit
    /// <c>success()</c> and let <c>publish</c> run after a lane failed, so none may stand there.
    /// </remarks>
    [TestMethod(DisplayName = "The release workflow cannot publish without the whole of CI")]
    public void The_release_cannot_publish_without_the_whole_of_ci()
    {
        Assert.IsTrue(
            Regex.IsMatch(WorkflowFile.Load(BuildWorkflow).Triggers, @"(?m)^  workflow_call:"),
            $"{BuildWorkflow} has no `workflow_call` trigger, so the release workflow cannot run its lanes.");

        var release = Release;
        var ciJobs = release.Jobs.Keys.Where(job => release.Key(job, "uses") == $"./.github/workflows/{BuildWorkflow}").ToList();

        Assert.AreNotEqual(
            0, ciJobs.Count,
            $"No job of {ReleaseWorkflow} calls ./.github/workflows/{BuildWorkflow}, so a release runs none of the lanes a "
            + "pull request runs, and nothing stops a tag on a commit whose CI failed.");

        Assert.IsTrue(release.Jobs.ContainsKey(PublishJob), $"{ReleaseWorkflow} has no `{PublishJob}` job.");

        var path = new HashSet<string>(StringComparer.Ordinal) { PublishJob };
        var pending = new Queue<string>(release.Needs(PublishJob));

        while (pending.TryDequeue(out var job))
            if (path.Add(job) && release.Jobs.ContainsKey(job))
                foreach (var need in release.Needs(job))
                    pending.Enqueue(need);

        Assert.IsTrue(
            ciJobs.Any(path.Contains),
            $"`{PublishJob}` does not depend on {string.Join(", ", ciJobs)} through `needs`, so it can publish before, "
            + "or without, every lane passing.");

        Assert.IsTrue(
            path.Contains(VerifyJob),
            $"`{PublishJob}` does not depend on `{VerifyJob}`, which packs and checks what it pushes.");

        var overriding = path
            .Where(job => release.Jobs.ContainsKey(job) && release.Key(job, "if") is { } condition && StatusFunction.IsMatch(condition))
            .ToList();

        Assert.AreEqual(
            0, overriding.Count,
            $"{string.Join(", ", overriding)} has a status function in its `if:`, which takes the place of the implicit "
            + $"success() and lets `{PublishJob}` run after a lane failed.");
    }

    /// <summary>
    /// <c>publish</c> says which events it runs for: a push, which is a tag <c>v*</c>, and a manual
    /// run that says it is no dry run.
    /// </summary>
    /// <remarks>
    /// Written the other way round, as what is excluded (<c>github.event_name != 'workflow_dispatch'
    /// || !inputs.dry_run</c>), the condition is true for every event the workflow does not know
    /// yet: add a <c>schedule</c> or a <c>release</c> trigger to <c>on:</c> for another purpose and
    /// it publishes. So each alternative names its event, nothing is negated, and the one push
    /// the workflow listens to is a tag.
    /// </remarks>
    [TestMethod(DisplayName = "The publish job names the events it runs for, and excludes none")]
    public void The_publish_job_names_the_events_it_runs_for()
    {
        var release = Release;
        var condition = release.Key(PublishJob, "if");

        Assert.IsNotNull(condition, $"The `{PublishJob}` job has no `if:`, so it runs for every event {ReleaseWorkflow} is triggered by, a dry run included.");

        var expression = Regex.Replace(condition, @"^\$\{\{\s*|\s*\}\}$", "");

        Assert.IsFalse(
            expression.Contains('!'),
            $"The `{PublishJob}` job's condition, '{expression}', negates something. A condition that says what is "
            + "excluded publishes for every event added to `on:` later; say which events publish.");

        var alternatives = expression.Split("||", StringSplitOptions.TrimEntries);
        var events = new List<string>();

        foreach (var alternative in alternatives)
        {
            var named = Regex.Match(alternative, @"github\.event_name\s*==\s*'(?<event>[a-z_]+)'");

            Assert.IsTrue(
                named.Success,
                $"'{alternative}', an alternative of the `{PublishJob}` job's condition, names no event "
                + "(github.event_name == '…'), so it holds for any.");

            events.Add(named.Groups["event"].Value);

            if (named.Groups["event"].Value == "workflow_dispatch")
                StringAssert.Matches(
                    alternative, new Regex(@"&&\s*inputs\.dry_run\s*==\s*false"),
                    $"A manual run publishes without saying that it is no dry run: '{alternative}'.");
        }

        CollectionAssert.AreEquivalent(
            new[] { "push", "workflow_dispatch" }, events,
            $"The `{PublishJob}` job runs for {string.Join(", ", events)}. A tag and a manual run that is no dry run publish; nothing else does.");

        // `push` is every push the workflow listens to, so that has to be tags `v*` and nothing else.
        var push = Regex.Match(release.Triggers, @"(?m)^  push:\s*\n(?<body>(?:    .*\n)+)");

        Assert.IsTrue(push.Success, $"{ReleaseWorkflow} has no `push:` trigger.");
        Assert.AreEqual(
            "tags:[\"v*\"]", push.Groups["body"].Value.Replace(" ", "").Trim(),
            $"{ReleaseWorkflow}'s push trigger is not tags `v*` alone. `{PublishJob}` runs for a push, so a branch there publishes from a branch.");

        StringAssert.Matches(
            release.Triggers, new Regex(@"(?m)^      dry_run:\s*\n(?:        .*\n)*?        default:\s*true\s*$"),
            "The `dry_run` input of a manual run does not default to true, so a run started without a thought publishes.");
    }

    /// <summary>
    /// The tag is checked against the version and does not set it: a mistyped tag stops before
    /// anything is packed, and no version is published that the build did not state.
    /// </summary>
    [TestMethod(DisplayName = "A tag that is not the version in Directory.Build.props stops the release")]
    [DataRow("v11.0.0-preview.1", "11.0.0-preview.1", 0)]
    [DataRow("v11.0.0", "11.0.0-preview.1", 1)]
    [DataRow("v11.0.0-preview.1", "11.0.0-preview.2", 1)]
    public void A_tag_that_is_not_the_version_stops_the_release(string tag, string version, int expected)
    {
        const string step = "The tag is the package version";
        var release = Release;

        StringAssert.Matches(
            release.Step(VerifyJob, step), new Regex(@"(?m)^        if: startsWith\(github\.ref, 'refs/tags/v'\)\s*$"),
            $"The step '{step}' does not run for every tag `v*`.");

        StringAssert.Contains(
            release.Run(VerifyJob, "Resolve version"), "-getProperty:Version",
            "The version is not MSBuild's evaluation of the Version property, so it is not what the build stamps onto the packages.");

        var result = InScratch(folder => release.RunStep(
            VerifyJob, step, folder,
            new Dictionary<string, string> { ["GITHUB_REF_NAME"] = tag, ["VERSION"] = version }));

        Assert.AreEqual(expected, result.ExitCode, $"tag {tag}, version {version}\n{result}");
    }

    /// <summary>
    /// The release's notes are the version's section of the changelog, with the links into this
    /// repository at the tag: the changelog links <c>blob/main</c>, and <c>main</c> moves on after
    /// the tag while the notes stay as published.
    /// </summary>
    /// <remarks>
    /// The step's own lines are run against a changelog of the test's: matching the text would pass
    /// with a rewrite that never matches, and the bash of a contributor's Mac (3.2) and of the
    /// runner (5.x) read a quoted replacement differently.
    /// </remarks>
    [TestMethod(DisplayName = "The release's notes are the version's section, with its links at the tag")]
    public void The_releases_notes_are_the_versions_section_with_its_links_at_the_tag()
    {
        var (result, notes) = Notes("11.0.0", "refs/tags/v11.0.0", SeededChangelog("2026-11-20"));

        Assert.AreEqual(0, result.ExitCode, result.ToString());
        Assert.AreEqual(
            string.Join("\n",
                $"The introduction, with [the guide]({Repository}/blob/v11.0.0/docs/moving-from-complexindexes-5x.md#conditions).",
                "",
                "### Fixed",
                "",
                $"- Docs: [the folder]({Repository}/tree/v11.0.0/docs/), [the issue]({Repository}/issues/35), [main twice]({Repository}/blob/v11.0.0/README.md) ({Repository}/blob/v11.0.0/CHANGELOG.md).",
                $"- Docs: [another repository]({Repository}.Extra/blob/main/README.md) and [another branch]({Repository}/blob/release/11.x/README.md) stay as written."),
            notes?.TrimEnd('\n'),
            $"The notes are written by {ReleaseWorkflow}'s step 'Release notes from the changelog'.");
    }

    /// <summary>
    /// <c>— unreleased</c> in the heading stops a tag (CHANGELOG.md says so above its first
    /// section), and so does a version with no section: the release would go out with notes that
    /// say it is not out, or with none. A run from a branch with no section goes on, so that a dry
    /// run can exercise the rest.
    /// </summary>
    [TestMethod(DisplayName = "A tag whose version is unreleased in the changelog, or not in it, stops before anything is packed")]
    public void A_tag_whose_version_has_no_dated_section_stops()
    {
        var (unreleased, _) = Notes("11.0.0", "refs/tags/v11.0.0", SeededChangelog("unreleased"));

        Assert.AreEqual(1, unreleased.ExitCode, $"A tag for a version whose heading says 'unreleased' went on:\n{unreleased}");
        StringAssert.Contains(unreleased.Output, "is not '## [11.0.0] — yyyy-mm-dd'", unreleased.ToString());

        // The step reads the heading's line to its end: a space behind the date is no date.
        var (padded, _) = Notes("11.0.0", "refs/tags/v11.0.0", SeededChangelog("2026-11-20 "));

        Assert.AreEqual(1, padded.ExitCode, $"A tag for a version whose heading has a space behind its date went on:\n{padded}");

        var (missing, _) = Notes("11.0.2", "refs/tags/v11.0.2", SeededChangelog("2026-11-20"));

        Assert.AreEqual(1, missing.ExitCode, $"A tag for a version the changelog does not have went on:\n{missing}");
        StringAssert.Contains(missing.Output, "has no section '## [11.0.2] — yyyy-mm-dd'", missing.ToString());

        var (dryRun, notes) = Notes("11.0.2", "refs/heads/main", SeededChangelog("2026-11-20"));

        Assert.AreEqual(0, dryRun.ExitCode, $"A run from a branch stopped at a version the changelog does not have yet:\n{dryRun}");
        StringAssert.Contains(dryRun.Output, "::warning::", dryRun.ToString());
        StringAssert.Contains(notes, "dry run", "A run without a section wrote notes that do not say so.");
    }

    /// <summary>
    /// A run from a branch whose version is headed <c>— unreleased</c> goes on with a warning and
    /// notes that say it is a dry run, as it does for a version with no section (#151).
    /// </summary>
    /// <remarks>
    /// <c>main</c> is in that state from the commit that opens a version to the one that dates it,
    /// so a dry run that stopped here could not rehearse the build, the pack checks and the SBOMs
    /// on it, nor reach <c>publish</c>'s approval. The tag's refusal of the same heading is
    /// <see cref="A_tag_whose_version_has_no_dated_section_stops"/>.
    /// </remarks>
    [TestMethod(DisplayName = "A dry run whose version is unreleased in the changelog goes on with a warning")]
    public void A_dry_run_whose_version_is_unreleased_goes_on()
    {
        var (dryRun, notes) = Notes("11.0.0", "refs/heads/main", SeededChangelog("unreleased"));

        Assert.AreEqual(0, dryRun.ExitCode, $"A run from a branch stopped at a version whose heading says 'unreleased':\n{dryRun}");
        StringAssert.Contains(dryRun.Output, "::warning::", dryRun.ToString());
        StringAssert.Contains(dryRun.Output, "A tag for 11.0.0 would stop here", dryRun.ToString());
        Assert.IsNotNull(notes, "A dry run with an 'unreleased' heading wrote no notes.");
        StringAssert.StartsWith(notes, "(dry run:", $"The notes of a dry run with an 'unreleased' heading do not say so first:\n{notes}");
        StringAssert.Contains(
            notes, $"[the guide]({Repository}/blob/v11.0.0/docs/moving-from-complexindexes-5x.md#conditions)",
            $"The notes of a dry run with an 'unreleased' heading are not the version's section:\n{notes}");
    }

    /// <summary>
    /// The repository's own changelog, read by the step that reads it on the day of the release,
    /// with the one edit the tagged commit makes: the date in place of <c>unreleased</c>.
    /// </summary>
    /// <remarks>
    /// <c>ChangelogConsistencyTests</c> reads the changelog with a reader of its own, and two
    /// readers can disagree: its first version trimmed a heading's line, and the step's
    /// <c>grep</c> does not, so a heading with a space behind it passed every test there and
    /// stopped the tag. Whatever the two disagree about next, the step is the one that decides,
    /// so it is asked.
    /// </remarks>
    [TestMethod(DisplayName = "The notes step takes the changelog as it stands, once the shipped version has its date")]
    public void The_notes_step_takes_the_changelog_as_it_stands()
    {
        var version = RepositoryLayout.ShippedVersion.ToString();
        var changelog = File.ReadAllText(RepositoryLayout.Changelog)
            .Replace($"## [{version}] — unreleased", $"## [{version}] — 2026-01-01", StringComparison.Ordinal);

        var (result, notes) = Notes(version, $"refs/tags/v{version}", changelog);

        Assert.AreEqual(
            0, result.ExitCode,
            $"{ReleaseWorkflow}'s step 'Release notes from the changelog' refuses CHANGELOG.md for a tag of {version}, "
            + $"with the date in place of 'unreleased':\n{result}");
        Assert.IsFalse(string.IsNullOrWhiteSpace(notes), $"The step wrote no notes for {version}.");
        Assert.IsFalse(
            notes.Contains($"{Repository}/blob/main/", StringComparison.Ordinal) || notes.Contains($"{Repository}/tree/main/", StringComparison.Ordinal),
            $"The notes of {version} link this repository at main:\n{notes}");
    }

    /// <summary>
    /// The GitHub release keeps a version with a suffix and a version older than the current
    /// Latest off Latest.
    /// </summary>
    /// <remarks>
    /// GitHub marks each new release Latest unless told otherwise, and Latest is what the
    /// repository's page shows. Every release before <c>11.0.0</c> is a preview, and one marked
    /// only <c>--prerelease</c> relies on the API to refuse it Latest, so it says
    /// <c>--latest=false</c> as well. Only script lines are read: the comment above them explains
    /// both rules, and a test that matched it would pass with the code deleted. Each flag is looked
    /// for on its own branch, so moving <c>--latest=false</c> out of the guard for an older
    /// version, which would keep every stable release off Latest, fails too.
    /// </remarks>
    [TestMethod(DisplayName = "The GitHub release keeps previews and an older version off Latest")]
    public void The_github_release_keeps_previews_and_an_older_version_off_latest()
    {
        var script = Release.Run(ReleaseJob, "Create the release if it does not exist")
            .Split('\n')
            .Select(line => line.Trim())
            .Where(line => line.Length > 0 && !line.StartsWith('#'))
            .ToList();

        int IndexOf(Predicate<string> predicate, int from = 0) => script.FindIndex(Math.Max(from, 0), predicate);

        var preview = IndexOf(line => line.StartsWith("if ", StringComparison.Ordinal) && line.Contains("\"$VERSION\" == *-*", StringComparison.Ordinal));

        Assert.IsTrue(
            preview >= 0,
            "The step no longer tells a version with a suffix (x.y.z-preview.N) apart, so a preview's tag would be published as a full release.");

        var stable = IndexOf(line => line == "else", preview);

        Assert.IsTrue(stable > preview, "The step's check for a prerelease has no `else` branch for a stable tag.");

        var previewFlags = IndexOf(line => line.Contains("flags+=(--prerelease --latest=false)", StringComparison.Ordinal), preview);

        Assert.IsTrue(previewFlags > preview && previewFlags < stable, "The step does not publish a preview as a prerelease that is not Latest.");

        var olderGuard = IndexOf(
            line => line.StartsWith("if ", StringComparison.Ordinal)
                    && line.Contains("sort -V", StringComparison.Ordinal)
                    && line.Contains("!= \"$VERSION\"", StringComparison.Ordinal),
            stable);
        var olderFlags = olderGuard < 0 ? -1 : IndexOf(line => line == "flags+=(--latest=false)", olderGuard);
        var guardEnd = olderGuard < 0 ? -1 : IndexOf(line => line == "fi", olderGuard);

        Assert.IsTrue(
            olderGuard > stable && olderFlags > olderGuard && olderFlags < guardEnd,
            "The step no longer compares a stable version with the current Latest by `sort -V` and passes --latest=false "
            + "for an older one only, so a tag for an older version would take Latest (or no stable release ever would).");

        Assert.IsTrue(
            script.Any(line => line.StartsWith("latest=\"$(gh release view --json tagName", StringComparison.Ordinal)),
            "The step does not read the current Latest release with a `gh release view` that names no tag.");

        Assert.IsTrue(
            IndexOf(line => line.StartsWith("gh release create", StringComparison.Ordinal) && line.Contains("\"${flags[@]}\"", StringComparison.Ordinal), guardEnd) > guardEnd,
            "The step's `gh release create` does not pass the flags it computed.");
    }

    /// <summary>
    /// <c>verify</c> runs the pack checks on the packages it is about to hand to <c>publish</c>, by
    /// a filter on the test class's name. A filter that matches nothing passes; the step reads the
    /// count back, but only on the day of the release, so the name is held here.
    /// </summary>
    [TestMethod(DisplayName = "The pack checks of the release are the tests of PackagingConventionTests, on the packed folder")]
    public void The_pack_checks_of_the_release_name_the_test_class()
    {
        const string step = "Pack checks";
        var release = Release;

        StringAssert.Contains(
            release.Run(VerifyJob, step), $"--filter \"ClassName~{nameof(PackagingConventionTests)}\"",
            $"The step '{step}' does not filter on {nameof(PackagingConventionTests)}, the class that reads the packages.");

        StringAssert.Matches(
            release.Step(VerifyJob, step), new Regex(@"(?m)^          SCHEMAKIT_PACKAGES:\s*\$\{\{ github\.workspace \}\}/dist\s*$"),
            $"The step '{step}' does not hand the tests the folder that was packed, so they pack a second time and check that.");
    }

    /// <summary>
    /// <c>verify</c> runs the consumer smoke tests on the folder it packed, which is the folder it
    /// uploads and <c>publish</c> pushes (#230): the PostgreSQL package's script and the SQL
    /// Server package's (#381). <c>ci</c> runs the same scripts on packages it packs itself: a
    /// package that differs from those by how <c>verify</c> builds or packs was restored by no
    /// consumer before it was on nuget.org.
    /// </summary>
    /// <remarks>
    /// The steps are run: <c>Pack</c> with a command in <c>dotnet</c>'s place that says where it
    /// packs, <c>Start SQL Server</c> with a <c>docker</c> that answers at once, and the smoke
    /// test's with scripts in the two <c>run.sh</c>'s places that say what they were handed. A step
    /// that calls a script with no folder passes every reading of its text and tests a second pack.
    /// </remarks>
    [TestMethod(DisplayName = "The release runs the consumer smoke tests on the folder it packed and publishes")]
    public void The_release_runs_the_consumer_smoke_test_on_the_folder_it_packed()
    {
        var release = Release;
        var verifying = release.Steps(VerifyJob).ToList();

        Assert.IsTrue(
            InOrder(verifying, "Pack", "Generate SBOMs", "Pack checks", SmokeStep, "Collect packages", "Upload packages"),
            $"The steps of `verify` run as: {string.Join(", ", verifying)}. The smoke test runs on what was packed, after the "
            + "pack checks, since its script builds over the kernel's bin/, and before the upload, so that a failure stops "
            + "the release before `publish` asks for its approval.");
        Assert.IsTrue(
            InOrder(verifying, StartSqlServerStep, SmokeStep),
            $"The steps of `verify` run as: {string.Join(", ", verifying)}. The SQL Server the smoke test is judged by is started before it.");

        InScratch(folder =>
        {
            var calls = Path.Combine(folder, "dotnet.txt");
            var pack = release.RunStep(
                VerifyJob, "Pack", folder, new Dictionary<string, string> { ["CALLS"] = calls },
                before: "dotnet() { echo \"$*\" >> \"$CALLS\"; }\n");

            Assert.AreEqual(0, pack.ExitCode, pack.ToString());

            var packed = Regex.Match(File.ReadAllText(calls), @"(?m)^pack .* -o (?<folder>\S+)\s*$");

            Assert.IsTrue(packed.Success, $"The step 'Pack' did not run `dotnet pack … -o <folder>`:\n{File.ReadAllText(calls)}");

            var name = packed.Groups["folder"].Value;
            var sqlServer = StartedSqlServer(folder, answers: true);

            Assert.AreEqual(0, sqlServer.Result.ExitCode, sqlServer.Result.ToString());
            Assert.IsNotNull(sqlServer.Connection, $"The step '{StartSqlServerStep}' put no SCHEMAKIT_TEST_MSSQL into the job's environment:\n{sqlServer.Result}");

            var (result, handed) = Smoke(folder, name, "exit 0", environment: new Dictionary<string, string> { ["SCHEMAKIT_TEST_MSSQL"] = sqlServer.Connection });

            Assert.AreEqual(
                0, result.ExitCode,
                $"The step '{SmokeStep}' fails on {name}/, the folder `dotnet {packed.Value.Trim()}` packs into, with smoke tests that pass:\n{result}");
            CollectionAssert.AreEqual(
                new[] { PostgresScript, SqlServerScript }, handed.Select(call => call.Script).ToList(),
                $"The step '{SmokeStep}' did not run each package's smoke test once:\n{result}");

            foreach (var call in handed)
                Assert.AreEqual(
                    Resolved(Path.Combine(folder, name)), call.Folder,
                    $"The step '{SmokeStep}' handed {call.Script} {(call.Folder.Length == 0 ? "no folder" : call.Folder)}, and "
                    + $"`dotnet {packed.Value.Trim()}` packs into {name}/. With no folder the script packs for itself, and with another "
                    + "one it tests packages nobody publishes.");

            // The same folder is what is uploaded, which is all `publish` has.
            StringAssert.Matches(
                release.Step(VerifyJob, "Upload packages"), new Regex($@"(?m)^            {Regex.Escape(name)}/\*\.nupkg\s*$"),
                $"The artifact of `verify` does not hold {name}/*.nupkg, the packages that were smoke-tested.");

            // The scripts are judged by a server each, and say so with exit 2 when they are given
            // none: the PostgreSQL script's connection string has to be the service's of this job,
            // and the SQL Server script's the one the job's own step started.
            var service = Regex.Match(
                release.Jobs[VerifyJob],
                @"(?m)^    services:[ \t]*\n(?:      .*\n)*?        image:[ \t]*postgres:\d+[ \t]*\n(?:        .*\n)*?          POSTGRES_PASSWORD:[ \t]*(?<password>\S+)[ \t]*\n(?:        .*\n)*?          - (?<port>\d+):5432[ \t]*$");

            Assert.IsTrue(service.Success, "`verify` has no PostgreSQL service with a password and a port, and the smoke test is judged by a server.");
            Assert.AreEqual(
                $"Host=localhost;Port={service.Groups["port"].Value};Username=postgres;Password={service.Groups["password"].Value};Database=postgres",
                handed[0].Server,
                $"The step '{SmokeStep}' does not hand the PostgreSQL smoke test the server `verify` starts as its service.");
            Assert.AreEqual(
                sqlServer.Connection, handed[1].Server,
                $"The step '{SmokeStep}' does not hand the SQL Server smoke test the server '{StartSqlServerStep}' started.");

            return 0;
        });
    }

    /// <summary>
    /// A SQL Server that does not answer stops <c>verify</c> where it is started, and puts no
    /// connection string into the job's environment: the SQL Server smoke test would otherwise
    /// stop on its own refusal to run without one, later and with less to say.
    /// </summary>
    [TestMethod(DisplayName = "A SQL Server that does not answer stops the release where it is started")]
    public void A_sql_server_that_does_not_answer_stops_the_release()
    {
        var (result, connection) = InScratch(folder => StartedSqlServer(folder, answers: false));

        Assert.AreNotEqual(0, result.ExitCode, $"The step '{StartSqlServerStep}' passed with a server that never answered:\n{result}");
        Assert.IsNull(connection, $"The step '{StartSqlServerStep}' put a connection string into the job's environment for a server that never answered.");
        StringAssert.Contains(result.Output, "::error::SQL Server did not accept a connection", result.ToString());
    }

    /// <summary>
    /// A smoke test that fails stops <c>verify</c>, and with it the release: <c>publish</c> needs
    /// the job (<see cref="The_release_cannot_publish_without_the_whole_of_ci" />). Each package's
    /// script on its own.
    /// </summary>
    [TestMethod(DisplayName = "A consumer smoke test that fails stops the release")]
    [DataRow(PostgresScript)]
    [DataRow(SqlServerScript)]
    public void A_consumer_smoke_test_that_fails_stops_the_release(string failing)
    {
        var (result, handed) = InScratch(folder => Smoke(folder, "dist", "exit 1", failing));

        Assert.AreEqual(failing, handed.LastOrDefault().Script, $"The smoke test {failing} was not run:\n{result}");
        Assert.AreNotEqual(0, result.ExitCode, $"The smoke test {failing} failed, and the step '{SmokeStep}' went on:\n{result}");
    }

    /// <summary>
    /// What is uploaded is what was checked: the smoke tests' scripts are handed the folder
    /// <c>publish</c> pushes, so a file either adds there, changes or takes away stops the release.
    /// </summary>
    /// <remarks>
    /// The scripts write nothing into a folder they are handed today, which was read from them and
    /// measured (#230, #381). The step does not rest on that: the scripts change with every path a
    /// consumer gets. One row is a file of the same length, which a listing of names and sizes
    /// would pass. Each row names the folder as <c>${1:?}</c>: handed none, a script that wrote to
    /// <c>$1/…</c> would write to the root of the machine.
    /// </remarks>
    [TestMethod(DisplayName = "A consumer smoke test that changes the packed folder stops the release")]
    [DataRow("echo more > \"${1:?}/Another.1.0.0.nupkg\"", PostgresScript)]
    [DataRow("mkdir \"${1:?}/obj\"", PostgresScript)]
    [DataRow("rm \"${1:?}/Kernel.1.0.0.snupkg\"", PostgresScript)]
    [DataRow("echo more >> \"${1:?}/Kernel.1.0.0.nupkg\"", PostgresScript)]
    [DataRow("printf 'the kernel, changed' > \"${1:?}/Kernel.1.0.0.nupkg\"", PostgresScript)]
    [DataRow("echo more > \"${1:?}/Another.1.0.0.nupkg\"", SqlServerScript)]
    [DataRow("printf 'the kernel, changed' > \"${1:?}/Kernel.1.0.0.nupkg\"", SqlServerScript)]
    public void A_consumer_smoke_test_that_changes_the_packed_folder_stops_the_release(string change, string changing)
    {
        var (result, handed) = InScratch(folder => Smoke(folder, "dist", change, changing));

        CollectionAssert.AreEqual(new[] { PostgresScript, SqlServerScript }, handed.Select(call => call.Script).ToList(), $"The smoke tests were not run once each:\n{result}");
        Assert.AreEqual(1, result.ExitCode, $"The smoke test {changing} ran `{change}` in the folder that is published, and the step '{SmokeStep}' passed:\n{result}");
        StringAssert.Contains(result.Output, "::error::The smoke test changed dist/", result.ToString());
    }

    /// <summary>
    /// <c>verify</c> runs <c>dotnet cyclonedx</c> after <c>dotnet tool restore</c>, which needs the
    /// tool in the manifest, at one version; what it writes has to be in the artifact, or the
    /// <c>release</c> job finds nothing to attach, after the packages are on nuget.org.
    /// </summary>
    /// <remarks>
    /// Where the steps stand is part of it. The SBOMs are written before the artifact is uploaded,
    /// or it has none; before the pack checks, so that nothing is written into <c>dist/</c> after
    /// it was checked; and they are attached once the release exists.
    /// </remarks>
    [TestMethod(DisplayName = "The SBOM tool is pinned in the tool manifest, and the SBOMs travel to the release")]
    public void The_sbom_tool_is_pinned_and_the_sboms_travel_to_the_release()
    {
        var manifest = Path.Combine(RepositoryLayout.Root, ".config", "dotnet-tools.json");

        Assert.IsTrue(File.Exists(manifest), "No tool manifest at .config/dotnet-tools.json, so `dotnet tool restore` restores nothing.");

        using var document = JsonDocument.Parse(File.ReadAllText(manifest));

        Assert.IsTrue(
            document.RootElement.GetProperty("tools").TryGetProperty("cyclonedx", out var tool)
            && Regex.IsMatch(tool.GetProperty("version").GetString() ?? "", $"^{ReleaseVersion.Pattern}$"),
            $"The tool manifest does not pin cyclonedx to one version, and {ReleaseWorkflow} runs `dotnet cyclonedx` after `dotnet tool restore`.");

        var release = Release;
        var generate = release.Run(VerifyJob, "Generate SBOMs").Split('\n').ToList();
        var restore = generate.FindIndex(line => line.Trim() == "dotnet tool restore");
        var run = generate.FindIndex(line => line.TrimStart().StartsWith("dotnet cyclonedx ", StringComparison.Ordinal));

        Assert.IsTrue(restore >= 0 && run > restore, "The step 'Generate SBOMs' does not restore the tools before it runs `dotnet cyclonedx`.");

        var verifying = release.Steps(VerifyJob).ToList();

        Assert.IsTrue(
            InOrder(verifying, "Pack", "Generate SBOMs", "Pack checks", "Collect packages", "Upload packages"),
            $"The steps of `verify` run as: {string.Join(", ", verifying)}. The SBOMs are written after the pack and before "
            + "the pack checks, so that dist/ is uploaded as it was checked, and before the upload, or the artifact has none.");

        var releasing = release.Steps(ReleaseJob).ToList();

        Assert.IsTrue(
            InOrder(releasing, "Download packages", "Create the release if it does not exist", "Attach the SBOMs"),
            $"The steps of `release` run as: {string.Join(", ", releasing)}. The SBOMs are attached once the artifact is "
            + "there and the release exists.");

        StringAssert.Matches(
            release.Step(VerifyJob, "Upload packages"), new Regex(@"(?m)^            dist/\*\.cdx\.json\s*$"),
            "The artifact of `verify` does not hold dist/*.cdx.json, so the SBOMs never reach the `release` job.");

        StringAssert.Matches(
            release.Run(ReleaseJob, "Attach the SBOMs"), new Regex(@"(?m)^gh release upload ""\$GITHUB_REF_NAME"" ""\$\{sboms\[@\]\}"""),
            "The `release` job does not attach the SBOMs to the release.");
    }

    /// <summary>
    /// An SBOM says what a consumer of the package takes on. A reference with
    /// <c>PrivateAssets="all"</c> never reaches a consumer, so it is named in the step's
    /// <c>--exclude-filter</c>; and a package that is named there is hidden with everything it
    /// brings, so it is one no project references in any other way.
    /// </summary>
    /// <remarks>
    /// <para>
    /// No project under <c>src/</c> has such a reference today, and the step has no filter. In
    /// <c>EFCore.ComplexIndexes</c> the one for <c>Microsoft.EntityFrameworkCore.Design</c> kept
    /// about 45 MSBuild and Roslyn components out of an SBOM whose nuspec declared one dependency.
    /// </para>
    /// <para>
    /// The references are MSBuild's, as it evaluates each project, and not the project file's
    /// text: one that <c>Directory.Build.props</c> gives every project is in no project file, and
    /// the SBOM tool lists it all the same.
    /// </para>
    /// </remarks>
    [TestMethod(DisplayName = "The SBOMs leave out what never reaches a consumer, and nothing else")]
    public void The_sboms_leave_out_what_never_reaches_a_consumer_and_nothing_else()
    {
        var references = RepositoryLayout.ShippingProjects().SelectMany(project => References(project).Packages).ToList();

        // The premise: the projects and their references are found.
        Assert.AreNotEqual(0, references.Count, "No package reference was found under src/, so none was checked.");

        var buildOnly = references.Where(reference => reference.BuildOnly).Select(reference => reference.Id).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var shipped = references.Where(reference => !reference.BuildOnly).Select(reference => reference.Id).ToHashSet(StringComparer.OrdinalIgnoreCase);

        var filtered = Regex.Matches(Release.Run(VerifyJob, "Generate SBOMs"), @"--exclude-filter\s+(\S+)")
            .SelectMany(match => match.Groups[1].Value.Trim('"', '\'').Split(',', StringSplitOptions.RemoveEmptyEntries))
            .Select(entry => entry.Split('@')[0])
            .ToHashSet(StringComparer.OrdinalIgnoreCase);

        var listed = buildOnly.Except(filtered, StringComparer.OrdinalIgnoreCase).Order(StringComparer.Ordinal).ToList();

        Assert.AreEqual(
            0, listed.Count,
            $"{string.Join(", ", listed)} is referenced with PrivateAssets=all under src/ and is not in the --exclude-filter of "
            + $"{ReleaseWorkflow}'s step 'Generate SBOMs', so the SBOM lists it and everything it brings as what a consumer takes on.");

        var hidden = filtered.Where(id => !buildOnly.Contains(id) || shipped.Contains(id)).Order(StringComparer.Ordinal).ToList();

        Assert.AreEqual(
            0, hidden.Count,
            $"{string.Join(", ", hidden)} is in the --exclude-filter of the step 'Generate SBOMs' and is no reference with "
            + "PrivateAssets=all in every project that has it, so the SBOM leaves out a dependency a consumer does take on.");
    }

    /// <summary>
    /// The step's own lines, run into a folder of the test's: one SBOM per package, which names the
    /// package at the version and what its project references.
    /// </summary>
    /// <remarks>
    /// In <c>EFCore.ComplexIndexes</c> a lane of the build workflow generates the SBOMs on every
    /// pull request, so that a step that is broken shows before the day of the release. Here this
    /// test does it. It restores the tool from nuget.org the first time; without a network and
    /// without <c>CI</c> it is inconclusive, as the tests that need a server are.
    /// </remarks>
    [TestMethod(DisplayName = "The SBOM step writes one SBOM per package, naming it and what it references")]
    [DoNotParallelize]
    public void The_sbom_step_writes_one_sbom_per_package()
    {
        var version = RepositoryLayout.ShippedVersion.ToString();
        var output = Directory.CreateTempSubdirectory("schemakit-sbom-").FullName;

        try
        {
            var result = Release.RunStep(
                VerifyJob, "Generate SBOMs", RepositoryLayout.Root,
                new Dictionary<string, string> { ["VERSION"] = version, ["DIST"] = output, ["DOTNET_NOLOGO"] = "true" });

            // The loop writes "==> id" before each package: without one, the tool was not restored.
            if (result.ExitCode != 0 && !result.Output.Contains("==> ", StringComparison.Ordinal)
                && !string.Equals(Environment.GetEnvironmentVariable("CI"), "true", StringComparison.OrdinalIgnoreCase))
                Assert.Inconclusive($"`dotnet tool restore` failed, and CI is not set: is nuget.org reachable?\n{result}");

            Assert.AreEqual(0, result.ExitCode, result.ToString());

            var projects = RepositoryLayout.ShippingProjects();
            var ids = projects.Select(Path.GetFileNameWithoutExtension).ToList();

            CollectionAssert.AreEquivalent(
                ids.Select(id => $"{id}.{version}.cdx.json").ToList(),
                Directory.EnumerateFiles(output).Select(Path.GetFileName).ToList(),
                "One SBOM per project under src/, named as the release attaches it.");

            foreach (var project in projects)
            {
                var id = Path.GetFileNameWithoutExtension(project);
                using var sbom = JsonDocument.Parse(File.ReadAllText(Path.Combine(output, $"{id}.{version}.cdx.json")));
                var subject = sbom.RootElement.GetProperty("metadata").GetProperty("component");

                Assert.AreEqual("library", subject.GetProperty("type").GetString(), $"{id}: the SBOM's subject is no library.");
                Assert.AreEqual(id, subject.GetProperty("name").GetString(), $"{id}: the SBOM's subject.");
                Assert.AreEqual(version, subject.GetProperty("version").GetString(), $"{id}: the SBOM's subject is not at the version that ships.");
                Assert.AreEqual($"pkg:nuget/{id}@{version}", subject.GetProperty("purl").GetString(), $"{id}: the SBOM's subject is not the package on nuget.org.");

                var components = sbom.RootElement.GetProperty("components").EnumerateArray()
                    .ToDictionary(c => c.GetProperty("name").GetString()!, c => c.GetProperty("version").GetString(), StringComparer.OrdinalIgnoreCase);
                var (packages, projectReferences) = References(project);

                // What the nuspec depends on: each package reference, and a referenced project of
                // this repository as the package it is, at this version. What never reaches a
                // consumer is not in it.
                foreach (var reference in packages)
                    Assert.AreEqual(
                        !reference.BuildOnly, components.ContainsKey(reference.Id),
                        reference.BuildOnly
                            ? $"{id}: the SBOM lists {reference.Id}, which is referenced with PrivateAssets=all and never reaches a consumer."
                            : $"{id}: the SBOM does not list {reference.Id}, which the project references.");

                foreach (var reference in projectReferences)
                    Assert.AreEqual(
                        version, components.GetValueOrDefault(reference),
                        $"{id}: the SBOM does not list {reference} at {version}, which the package depends on at exactly that version.");
            }
        }
        finally
        {
            Directory.Delete(output, recursive: true);
        }
    }

    /// <summary>
    /// Publishing goes through <c>release.yml</c> and Trusted Publishing, and nowhere else. A second
    /// path, a script or a workflow with an API key, is the one that leaves a check out.
    /// </summary>
    [TestMethod(DisplayName = "There is one publishing path, and it holds no API key")]
    public void There_is_one_publishing_path()
    {
        var pushing = new List<string>();

        foreach (var fileName in WorkflowFile.All())
        {
            var workflow = WorkflowFile.Load(fileName);
            pushing.AddRange(workflow.Jobs.Keys
                .Where(job => Regex.IsMatch(workflow.Script(job), @"\bnuget\s+push\b"))
                .Select(job => $"{fileName}: {job}"));
        }

        CollectionAssert.AreEqual(
            new[] { $"{ReleaseWorkflow}: {PublishJob}" }, pushing,
            $"`nuget push` is run by: {string.Join("; ", pushing)}. Only the `{PublishJob}` job of {ReleaseWorkflow} publishes.");

        var scripts = RepositoryLayout.Files().Where(path => path.EndsWith(".sh", StringComparison.Ordinal)).ToList();

        Assert.AreNotEqual(0, scripts.Count, "No script was found in the repository, so none was read.");

        var publishing = scripts
            .Where(script => File.ReadLines(script).Any(line => !line.TrimStart().StartsWith('#') && Regex.IsMatch(line, @"\bnuget\s+push\b")))
            .Select(RepositoryLayout.Relative)
            .ToList();

        Assert.AreEqual(
            0, publishing.Count,
            $"{string.Join(", ", publishing)} pushes to a NuGet source. Publishing goes through {ReleaseWorkflow}; a script "
            + "beside it is the path that leaves a check out.");

        var secrets = Regex.Matches(Release.Text, @"secrets\.(?<name>[A-Za-z_][A-Za-z0-9_]*)")
            .Select(match => match.Groups["name"].Value)
            .Distinct()
            .ToList();

        CollectionAssert.AreEqual(
            new[] { "NUGET_USER" }, secrets,
            $"{ReleaseWorkflow} reads the secrets {string.Join(", ", secrets)}. The key that publishes is issued for one hour "
            + "by the OIDC login; the one secret is the profile name, which is no credential.");
    }

    private static readonly ConcurrentDictionary<string, (List<(string Id, bool BuildOnly)> Packages, List<string> Projects)> Evaluated = new(StringComparer.Ordinal);

    /// <summary>
    /// What a project references, as MSBuild evaluates it: its packages, each with whether it is
    /// build-only (<c>PrivateAssets="all"</c>), and the projects of this repository that its package
    /// depends on, by their names.
    /// </summary>
    private static (List<(string Id, bool BuildOnly)> Packages, List<string> Projects) References(string project)
        => Evaluated.GetOrAdd(project, static path =>
        {
            var result = Bash.Run(
                "dotnet msbuild \"$PROJECT\" -getItem:PackageReference -getItem:ProjectReference", RepositoryLayout.Root,
                new Dictionary<string, string> { ["PROJECT"] = path, ["DOTNET_NOLOGO"] = "true" }, pipefail: true);

            Assert.AreEqual(0, result.ExitCode, $"MSBuild could not evaluate {RepositoryLayout.Relative(path)}:\n{result}");

            using var document = JsonDocument.Parse(result.Output);
            var items = document.RootElement.GetProperty("Items");

            return (
                [.. items.GetProperty("PackageReference").EnumerateArray().Select(item => (
                    item.GetProperty("Identity").GetString()!,
                    item.TryGetProperty("PrivateAssets", out var assets) && string.Equals(assets.GetString(), "all", StringComparison.OrdinalIgnoreCase)))],
                // A project referenced with PrivateAssets=all is in no nuspec: the analyzer, which
                // the kernel packs as a file of its own (#31).
                [.. items.GetProperty("ProjectReference").EnumerateArray()
                    .Where(item => !(item.TryGetProperty("PrivateAssets", out var assets) && string.Equals(assets.GetString(), "all", StringComparison.OrdinalIgnoreCase)))
                    .Select(item => item.GetProperty("Filename").GetString()!)]);
        });

    /// <summary>Whether the names stand in the list, in this order.</summary>
    private static bool InOrder(List<string> steps, params string[] names)
    {
        var at = names.Select(name => steps.IndexOf(name)).ToList();
        return at.All(index => index >= 0) && at.SequenceEqual(at.Order());
    }

    /// <summary>A changelog with the section of 11.0.0 between a newer and an older one.</summary>
    private static string SeededChangelog(string date) => string.Join("\n",
        "# Changelog",
        "",
        "## [11.0.1] — 2026-12-01",
        "",
        "### Fixed",
        "",
        $"- Docs: not this one ({Repository}/blob/main/docs/moving-from-complexindexes-5x.md).",
        "",
        $"## [11.0.0] — {date}",
        "",
        $"The introduction, with [the guide]({Repository}/blob/main/docs/moving-from-complexindexes-5x.md#conditions).",
        "",
        "### Fixed",
        "",
        $"- Docs: [the folder]({Repository}/tree/main/docs/), [the issue]({Repository}/issues/35), [main twice]({Repository}/blob/main/README.md) ({Repository}/blob/main/CHANGELOG.md).",
        $"- Docs: [another repository]({Repository}.Extra/blob/main/README.md) and [another branch]({Repository}/blob/release/11.x/README.md) stay as written.",
        "",
        "## [11.0.0-preview.1] — 2026-11-17",
        "",
        "### Added",
        "",
        "- Exclusion constraints: nor this one.",
        "");

    /// <summary>Runs the step that writes the release's notes in a folder that holds the given changelog.</summary>
    private static (Bash.Result Result, string? Notes) Notes(string version, string gitRef, string changelog)
        => InScratch(folder =>
        {
            File.WriteAllText(Path.Combine(folder, "CHANGELOG.md"), changelog);

            var result = Release.RunStep(
                VerifyJob, "Release notes from the changelog", folder,
                new Dictionary<string, string>
                {
                    ["VERSION"] = version,
                    ["REPO_URL"] = Repository,
                    ["GITHUB_REF"] = gitRef,
                    ["GITHUB_STEP_SUMMARY"] = Path.Combine(folder, "summary.md"),
                });

            var notes = Path.Combine(folder, "dist", "release-notes.md");
            return (result, File.Exists(notes) ? File.ReadAllText(notes) : null);
        });

    /// <summary>
    /// Runs the smoke test's step of <c>verify</c> in a folder that holds a packed folder of that
    /// name and, in the places of the two consumer smoke tests, scripts of the test's own: each
    /// writes down which it is, the folder it was handed and the server it was given, and then
    /// does what the test says, if it is the one named, or passes.
    /// </summary>
    private static (Bash.Result Result, List<(string Script, string Folder, string Server)> Handed) Smoke(
        string folder, string packed, string then, string which = PostgresScript, IReadOnlyDictionary<string, string>? environment = null)
    {
        var dist = Directory.CreateDirectory(Path.Combine(folder, packed)).FullName;

        File.WriteAllText(Path.Combine(dist, "Kernel.1.0.0.nupkg"), "the kernel, as packed");
        File.WriteAllText(Path.Combine(dist, "Kernel.1.0.0.snupkg"), "its symbols");
        File.WriteAllText(Path.Combine(dist, "Kernel.1.0.0.cdx.json"), "{}");
        File.WriteAllText(Path.Combine(dist, "release-notes.md"), "The notes.");

        var handed = Path.Combine(folder, "handed.txt");

        foreach (var (script, server) in new[] { (PostgresScript, "SCHEMAKIT_TEST_PG"), (SqlServerScript, "SCHEMAKIT_TEST_MSSQL") })
        {
            var path = Path.Combine(folder, script);
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);

            // One line per run: which script, the folder as the system names it, or nothing, then the server.
            File.WriteAllText(path, string.Join("\n",
                "#!/usr/bin/env bash",
                $"printf '%s\\t%s\\t%s\\n' '{script}' \"$([[ -d ${{1:-}} ]] && cd \"$1\" && pwd -P)\" \"${{{server}:-}}\" >> \"$HANDED\"",
                script == which ? then : "exit 0",
                ""));
            Assert.AreEqual(0, Bash.Run("chmod +x \"$SCRIPT\"", folder, new Dictionary<string, string> { ["SCRIPT"] = path }, pipefail: true).ExitCode);
        }

        var given = new Dictionary<string, string>
        {
            ["HANDED"] = handed,
            ["RUNNER_TEMP"] = Directory.CreateDirectory(Path.Combine(folder, "runner-temp")).FullName,
            ["GITHUB_STEP_SUMMARY"] = Path.Combine(folder, "summary.md"),
        };
        foreach (var (variable, value) in environment ?? new Dictionary<string, string>())
            given[variable] = value;

        var result = Release.RunStep(VerifyJob, SmokeStep, folder, given);

        return (result, File.Exists(handed)
            ? [.. File.ReadAllLines(handed).Select(line => line.Split('\t')).Select(parts => (parts[0], parts[1], parts[2]))]
            : []);
    }

    /// <summary>
    /// Runs <c>Start SQL Server</c> with a <c>docker</c> whose <c>exec</c> succeeds, or never does,
    /// and a <c>sleep</c> that returns at once, and reads what the step put into the job's
    /// environment.
    /// </summary>
    private static (Bash.Result Result, string? Connection) StartedSqlServer(string folder, bool answers)
    {
        var environment = Path.Combine(folder, "github-env");
        File.WriteAllText(environment, "");

        var result = Release.RunStep(
            VerifyJob, StartSqlServerStep, folder,
            new Dictionary<string, string> { ["GITHUB_ENV"] = environment, ["ANSWERS"] = answers ? "1" : "0" },
            before: "docker() { case $1 in exec) [[ $ANSWERS == 1 ]] ;; *) return 0 ;; esac; }\nsleep() { :; }\n");

        var connection = File.ReadAllLines(environment)
            .Where(line => line.StartsWith("SCHEMAKIT_TEST_MSSQL=", StringComparison.Ordinal))
            .Select(line => line["SCHEMAKIT_TEST_MSSQL=".Length..])
            .SingleOrDefault();

        return (result, connection);
    }

    /// <summary>A folder as the system names it, with every link on its way followed, as <c>pwd -P</c> says it.</summary>
    private static string Resolved(string folder)
        => Bash.Run("pwd -P", folder, new Dictionary<string, string>(), pipefail: true).Output.TrimEnd('\n');

    private static T InScratch<T>(Func<string, T> run)
    {
        var folder = Directory.CreateTempSubdirectory("schemakit-release-").FullName;

        try
        {
            return run(folder);
        }
        finally
        {
            Directory.Delete(folder, recursive: true);
        }
    }
}
