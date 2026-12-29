using CodoMetis.EFCore.SchemaKit.Tests.Harness;

namespace CodoMetis.EFCore.SchemaKit.Tests.Conventions;

/// <summary>
/// Holds the build workflow's <c>CI</c> gate to the one rule the protection of <c>main</c> rests
/// on: it sees every lane, and it passes only when each of them succeeded. Ported from
/// <c>EFCore.ComplexIndexes</c>.
/// </summary>
/// <remarks>
/// <c>CI</c> is the one check to require and no lane is required by name, because GitHub reports a
/// skipped job as Success even on a required check. That moves the guard into the workflow, where
/// nothing else notices it decay: a lane left out of the gate's <c>needs</c> runs, fails, and the
/// pull request merges; and a gate without <c>if: always()</c> is itself skipped when a lane
/// fails, which the protection reads as Success. <c>release.yml</c> and <c>nightly.yml</c> call
/// this workflow and rely on the same gate.
/// </remarks>
[TestClass]
public sealed class WorkflowGateConventionTests
{
    /// <summary>The build workflow, which every push and pull request runs.</summary>
    private const string BuildWorkflow = "dotnet.yml";

    /// <summary>The gate's job id.</summary>
    private const string GateJob = "ci";

    /// <summary>The gate's name: the context to require on <c>main</c>.</summary>
    private const string GateContext = "CI";

    private static WorkflowFile Build => WorkflowFile.Load(BuildWorkflow);

    [TestMethod(DisplayName = "The build workflow's gate reports under the context that is required")]
    public void The_gate_reports_under_the_required_context()
    {
        var workflow = Build;

        Assert.IsTrue(workflow.Jobs.ContainsKey(GateJob), $"{BuildWorkflow} has no `{GateJob}` job, the gate.");

        Assert.AreEqual(
            GateContext, workflow.Key(GateJob, "name"),
            $"The `{GateJob}` job no longer reports as '{GateContext}'. That context is the one required on main; "
            + "a renamed gate leaves it required and never reported, which hangs every pull request instead of failing it.");

        var others = workflow.Jobs.Keys.Where(job => job != GateJob && workflow.Key(job, "name") == GateContext).ToList();

        Assert.AreEqual(0, others.Count, $"{string.Join(", ", others)} reports as '{GateContext}' too, so the required context no longer names the gate alone.");
    }

    [TestMethod(DisplayName = "The gate runs whatever happened to the lanes")]
    public void The_gate_runs_whatever_happened_to_the_lanes()
    {
        var condition = Build.Key(GateJob, "if");

        Assert.IsTrue(
            condition is "always()" or "${{ always() }}",
            $"The `{GateJob}` job's condition is '{condition ?? "(none)"}', not always(). Without it the gate is "
            + "skipped when a lane fails, and GitHub reports a skipped required check as Success.");
    }

    [TestMethod(DisplayName = "Every lane of the build workflow is in the gate's needs")]
    public void Every_lane_is_in_the_gates_needs()
    {
        var workflow = Build;
        var needs = workflow.Needs(GateJob);
        var lanes = workflow.Jobs.Keys.Where(job => job != GateJob).ToList();
        var missing = lanes.Where(job => !needs.Contains(job)).ToList();

        Assert.AreNotEqual(0, lanes.Count, $"{BuildWorkflow} has no job but the gate, so the gate passes on nothing.");
        Assert.AreEqual(
            0, missing.Count,
            $"{string.Join(", ", missing)} is not in the `{GateJob}` job's needs. Only '{GateContext}' is required, "
            + "so a lane the gate does not need can fail and the pull request still merges.");
    }

    /// <summary>
    /// The gate reads <c>needs</c> whole, so a lane added there is checked without a second list
    /// to keep in step, and it takes <c>success</c> alone: skipped and cancelled are what a
    /// required check cannot tell from a pass, which is the reason the gate exists. The one skip it
    /// takes is of a pull request that changes no code (#814), below.
    /// </summary>
    [TestMethod(DisplayName = "The gate fails on any result but success, for every job it needs")]
    public void The_gate_fails_on_any_result_but_success()
    {
        var script = Build.Script(GateJob);

        StringAssert.Contains(
            script, "toJSON(needs)",
            $"The `{GateJob}` job does not read the results from `toJSON(needs)`, so a lane added to its needs "
            + "would not be checked without a second edit.");

        StringAssert.Contains(
            script, "!= \"success\"",
            $"The `{GateJob}` job does not fail on every result other than success. A skipped or a cancelled lane must fail it.");
    }

    /// <summary>
    /// No job says <c>continue-on-error</c>. It lets a workflow run pass when the job fails, which
    /// is the one thing the gate is there to stop: a lane that carries it can fail and be no
    /// failure to anything that reads its result. The jobs of <c>release.yml</c> and
    /// <c>nightly.yml</c> are held to it as well, since <c>publish</c> and the report rest on
    /// their jobs' results the same way.
    /// </summary>
    /// <remarks>
    /// A step may say it, for a step whose failure the job handles itself. A job may not, whatever
    /// the value: one that reads it from the matrix goes on for some rows.
    /// </remarks>
    [TestMethod(DisplayName = "No job of any workflow goes on after an error")]
    public void No_job_goes_on_after_an_error()
    {
        var jobs = 0;
        var offenders = new List<string>();

        foreach (var fileName in WorkflowFile.All())
        {
            var workflow = WorkflowFile.Load(fileName);

            foreach (var job in workflow.Jobs.Keys)
            {
                jobs++;
                if (workflow.Key(job, "continue-on-error") is { } value && value != "false")
                    offenders.Add($"{fileName}: {job} (continue-on-error: {value})");
            }
        }

        Assert.AreNotEqual(0, jobs, "No job of any workflow was found, so none was read.");
        Assert.AreEqual(
            0, offenders.Count,
            $"{string.Join(", ", offenders)}. A job with continue-on-error lets the run pass when it fails, which is what "
            + "the gate, the release's `needs` and the nightly report are there to stop.");
    }

    /// <summary>
    /// A <c>run:</c> script that pipes runs with <c>pipefail</c>, in every workflow. Without it the
    /// status of <c>dotnet test … | tee</c> is <c>tee</c>'s: a step whose tests failed was green
    /// (#150), and its lane reported <c>success</c> to the gate, which is a lane that cannot fail.
    /// </summary>
    /// <remarks>
    /// Asked of each file by itself: a workflow that is called takes nothing from its caller, so
    /// <c>release.yml</c>'s default does not reach the lanes of <c>dotnet.yml</c>. What counts as
    /// a pipe, and where the test errs, is <see cref="PipedScript" />'s to say.
    /// </remarks>
    [TestMethod(DisplayName = "Every piped script of a workflow runs with pipefail")]
    public void Every_piped_script_of_a_workflow_runs_with_pipefail()
    {
        var piped = 0;
        var offenders = new List<string>();

        foreach (var fileName in WorkflowFile.All())
        {
            var workflow = WorkflowFile.Load(fileName);

            foreach (var job in workflow.Jobs.Keys)
            foreach (var step in workflow.Scripts(job))
            {
                if (PipedScript.Pipes(step.Script)) piped++;
                if (PipedScript.WhyNotHeld(step.Script, step.Pipefail) is { } why) offenders.Add($"{fileName}, {job}, '{step.Name}': {why}");
            }
        }

        Assert.AreNotEqual(0, piped, "No script of any workflow pipes, so none was held to pipefail.");
        Assert.AreEqual(
            0, offenders.Count,
            "The status of a pipe in these steps is its last command's, so a command that fails ahead of it leaves the step green. "
            + "State `defaults: run: shell: bash` in the workflow, or `set -o pipefail` ahead of the first pipe:\n" + string.Join("\n", offenders));
    }

    /// <summary>
    /// The scripts of the repository are held to it as well, wherever they are: a workflow's step
    /// has no pipe where the script it calls has two, and a script is a process of its own, which
    /// takes no <c>pipefail</c> from the shell of the step that starts it. So each says it itself.
    /// </summary>
    [TestMethod(DisplayName = "Every script of the repository that pipes sets pipefail ahead of its first pipe")]
    public void Every_script_of_the_repository_that_pipes_sets_pipefail()
    {
        var scripts = RepositoryLayout.Files().Where(file => Path.GetExtension(file) == ".sh")
            .Select(file => (Name: RepositoryLayout.Relative(file), Text: File.ReadAllText(file).ReplaceLineEndings("\n")))
            .ToList();

        Assert.IsTrue(
            scripts.Any(script => script.Name == ".github/scripts/pr-hygiene.sh" && PipedScript.Pipes(script.Text)),
            "pr-hygiene.sh was not found among the repository's scripts, or was read with no pipe in it.");

        var offenders = scripts
            .Select(script => (script.Name, Why: PipedScript.WhyNotHeld(script.Text, pipefailFromTheShell: false)))
            .Where(script => script.Why is not null)
            .Select(script => $"{script.Name}: {script.Why}")
            .ToList();

        Assert.AreEqual(0, offenders.Count, "Say `set -o pipefail` ahead of the first pipe, at the start of a line:\n" + string.Join("\n", offenders));
    }

    /// <summary>
    /// The gate's script, run with the results a runner hands it: the two tests above match its
    /// text, and a comparison that is written and never reached matches too.
    /// </summary>
    [TestMethod(DisplayName = "The gate's script passes on success alone, and not on an empty needs")]
    [DataRow("""{"test":{"result":"success"},"probes":{"result":"success"}}""", 0)]
    [DataRow("""{"test":{"result":"success"},"probes":{"result":"failure"}}""", 1)]
    [DataRow("""{"test":{"result":"success"},"probes":{"result":"skipped"}}""", 1)]
    [DataRow("""{"test":{"result":"cancelled"},"probes":{"result":"success"}}""", 1)]
    [DataRow("""{"changes":{"result":"success","outputs":{"code":"true"}},"test":{"result":"success"}}""", 0)]
    [DataRow("""{"changes":{"result":"success","outputs":{"code":"true"}},"test":{"result":"skipped"}}""", 1)]
    [DataRow("""{"changes":{"result":"success","outputs":{"code":"false"}},"test":{"result":"skipped"},"pages":{"result":"success"}}""", 0)]
    [DataRow("""{"changes":{"result":"success","outputs":{"code":"false"}},"test":{"result":"skipped"},"pages":{"result":"failure"}}""", 1)]
    [DataRow("""{"changes":{"result":"success","outputs":{"code":"false"}},"test":{"result":"cancelled"},"pages":{"result":"success"}}""", 1)]
    [DataRow("""{"changes":{"result":"failure","outputs":{}},"test":{"result":"skipped"},"pages":{"result":"success"}}""", 1)]
    [DataRow("{}", 1)]
    public void The_gates_script_passes_on_success_alone(string needs, int expected)
    {
        var folder = Directory.CreateTempSubdirectory("schemakit-gate-").FullName;

        try
        {
            var result = Build.RunStep(
                GateJob, "Every lane succeeded", folder,
                new Dictionary<string, string> { ["NEEDS"] = needs, ["GITHUB_STEP_SUMMARY"] = Path.Combine(folder, "summary.md") });

            Assert.AreEqual(expected, result.ExitCode, $"needs = {needs}\n{result}");
        }
        finally
        {
            Directory.Delete(folder, recursive: true);
        }
    }

    /// <summary>The lanes a pull request of pages alone has: the one that says so, and the two that read them.</summary>
    private static readonly string[] Unconditional = ["changes", "pages", "probes"];

    /// <summary>
    /// A lane is skipped where no code changed and for no other reason, since the gate takes every
    /// skip there for that one. And the lanes that read the pages have no condition and need
    /// nothing, so that nothing skips them.
    /// </summary>
    [TestMethod(DisplayName = "Every lane but those that read the pages is skipped where no code changed, and only there")]
    public void Every_lane_but_those_that_read_the_pages_is_skipped_where_no_code_changed()
    {
        var workflow = Build;

        foreach (var job in workflow.Jobs.Keys.Where(job => job != GateJob))
        {
            var heavy = !Unconditional.Contains(job);

            Assert.AreEqual(heavy ? "needs.changes.outputs.code == 'true'" : null, workflow.Key(job, "if"), $"The condition of `{job}`.");
            Assert.AreEqual(heavy ? "changes" : "", string.Join(", ", workflow.Needs(job)), $"What `{job}` needs.");
        }

        Assert.IsEmpty(Unconditional.Except(workflow.Jobs.Keys).ToList(), "A lane that reads the pages is gone.");
        StringAssert.Contains(workflow.Script("changes"), "code: ${{ steps.changed.outputs.code }}");
        StringAssert.Contains(workflow.Script("changes"), "EVENT: ${{ github.event_name }}");
        StringAssert.Contains(workflow.Script("changes"), "fetch-depth: 2", "The step compares the checkout with its first parent.");
    }

    /// <summary>
    /// The step that says whether code changed, run in a repository with the merge a pull request's
    /// checkout is. The base has gained code meanwhile, which is no change of the pull request's.
    /// </summary>
    [TestMethod(DisplayName = "A pull request changes no code when every file it touches is a page or an instruction")]
    [DataRow("false", "README.md", "CHANGELOG.md", "CLAUDE.md", "docs/row-guards.md", "design/row-guard.md", "src/Package/README.md", "spikes/A/README.md")]
    [DataRow("false", ".claude/skills/plain-docs/SKILL.md", ".github/ISSUE_TEMPLATE/bug.yml", ".github/PULL_REQUEST_TEMPLATE.md")]
    [DataRow("true", "README.md", "src/Package/Code.cs")]
    [DataRow("true", "src/Package/Code.cs", "README.md")]
    [DataRow("true", ".github/workflows/dotnet.yml")]
    [DataRow("true", ".github/scripts/pr-hygiene.sh")]
    [DataRow("true", "Directory.Build.props")]
    [DataRow("true", "analyzers/Analyzer/AnalyzerReleases.Shipped.md")]
    [DataRow("true", "test/Fixtures/notes.md")]
    [DataRow("true", "docs/check-the-database.md")]
    [DataRow("true", "docs/write-your-own-package.md")]
    [DataRow("true", "a kind of file nobody thought of")]
    [DataRow("true")]
    public void A_pull_request_changes_no_code_when_every_file_is_a_page(string code, params string[] files)
    {
        Assert.AreEqual(code, CodeOf("pull_request", files));

        // Every other event runs everything.
        foreach (var other in new[] { "push", "schedule", "workflow_dispatch" })
            Assert.AreEqual("true", CodeOf(other, files), other);
    }

    [TestMethod(DisplayName = "Code that is renamed to a page is a change of code")]
    public void Code_that_is_renamed_to_a_page_is_a_change_of_code()
        => Assert.AreEqual("true", CodeOf("pull_request", ["docs/was-code.md"], removed: "src/Package/Kept.cs"));

    private static string CodeOf(string @event, string[] files, string? removed = null)
    {
        var folder = Directory.CreateTempSubdirectory("schemakit-changes-").FullName;

        try
        {
            var output = Path.Combine(folder, "output.txt");
            var repository = Directory.CreateDirectory(Path.Combine(folder, "repository")).FullName;
            const string git = "git() { command git -c user.name=test -c user.email=test@example.invalid -c commit.gpgsign=false -c core.hooksPath=/dev/null \"$@\"; }\n";

            Assert.AreEqual(0, Bash.Run(
                git + """
                git init -q -b main
                mkdir -p src/Package && echo 'the same text' > src/Package/Kept.cs
                git add -A && git commit -q -m base
                git checkout -q -b change
                """, repository, new Dictionary<string, string>(), pipefail: true).ExitCode);

            foreach (var file in files)
            {
                Directory.CreateDirectory(Path.GetDirectoryName(Path.Combine(repository, file))!);
                File.WriteAllText(Path.Combine(repository, file), "the same text\n");
            }

            if (removed is not null) File.Delete(Path.Combine(repository, removed));

            var merged = Bash.Run(
                git + """
                git add -A && git commit -q --allow-empty -m change
                git checkout -q main
                echo 'gained' > Gained.cs
                git add -A && git commit -q -m gained
                git merge -q --no-ff -m merge change
                """, repository, new Dictionary<string, string>(), pipefail: true);
            Assert.AreEqual(0, merged.ExitCode, merged.ToString());

            var result = Build.RunStep(
                "changes", "Whether code changed", repository,
                new Dictionary<string, string> { ["EVENT"] = @event, ["GITHUB_OUTPUT"] = output, ["GITHUB_STEP_SUMMARY"] = Path.Combine(folder, "summary.md") });

            Assert.AreEqual(0, result.ExitCode, result.ToString());
            return File.ReadAllText(output).Trim() switch { "code=true" => "true", "code=false" => "false", var other => other };
        }
        finally
        {
            Directory.Delete(folder, recursive: true);
        }
    }
}
