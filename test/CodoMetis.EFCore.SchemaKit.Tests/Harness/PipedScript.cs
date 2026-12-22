using System.Text.RegularExpressions;

namespace CodoMetis.EFCore.SchemaKit.Tests.Harness;

/// <summary>
/// Whether a bash script that pipes does so with <c>pipefail</c>: without it a pipe's status is its
/// last command's, and <c>dotnet test … | tee</c> is green with a failed test (#150).
/// </summary>
/// <remarks>
/// <para>
/// No bash parser, and it errs to one side. Every <c>|</c> that is no <c>||</c> counts as a pipe
/// wherever it stands but on a comment's line, in a string too: <c>"$(gh issue list | head)"</c> is
/// a pipe in one. A <c>|</c> that is none asks for a <c>pipefail</c> the script does not need,
/// which costs nothing; a pipe taken for something else would be passed over.
/// </para>
/// <para>
/// What it does not see is a pipe that a shell started by the script runs, as in
/// <c>bash -c '… | …'</c>: that shell takes no <c>pipefail</c> from the one that starts it. No
/// workflow has one.
/// </para>
/// </remarks>
internal static class PipedScript
{
    // At the start of a line: `set` inside a function or an `if` may not run, and one in a subshell
    // ends with it.
    private static readonly Regex SetsPipefail = new(@"(?m)^set[ \t]+(?:[^\s;|&]+[ \t]+)*?-[A-Za-z]*o[ \t]+pipefail\b", RegexOptions.Compiled);

    private static readonly Regex UnsetsPipefail = new(@"\bset[ \t]+(?:[^\s;|&]+[ \t]+)*?\+[A-Za-z]*o[ \t]+pipefail\b", RegexOptions.Compiled);

    public static bool Pipes(string script) => FirstPipe(Code(script)) >= 0;

    /// <summary>
    /// Null when the script pipes nowhere, or everywhere with <c>pipefail</c>: from the shell it is
    /// run with, or because it says so ahead of its first pipe. Otherwise what is wrong.
    /// </summary>
    public static string? WhyNotHeld(string script, bool pipefailFromTheShell)
    {
        var code = Code(script);
        var pipe = FirstPipe(code);

        if (pipe < 0) return null;
        if (UnsetsPipefail.IsMatch(code)) return "it pipes, and turns pipefail off";
        if (pipefailFromTheShell) return null;

        return SetsPipefail.Match(code) switch
        {
            { Success: false } => "it pipes without pipefail",
            var set when set.Index > pipe => "it pipes before it sets pipefail",
            _ => null,
        };
    }

    private static string Code(string script)
        => string.Join('\n', script.Split('\n').Where(line => !line.TrimStart().StartsWith('#')));

    private static int FirstPipe(string code) => code.Replace("||", "  ", StringComparison.Ordinal).IndexOf('|');
}
