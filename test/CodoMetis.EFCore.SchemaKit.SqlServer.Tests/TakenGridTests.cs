using CodoMetis.EFCore.SchemaKit.SqlServer.Tests.Harness;

namespace CodoMetis.EFCore.SchemaKit.SqlServer.Tests;

/// <summary>
/// The diff passes nothing the server refuses for a column's type or option (#559), but for what
/// is on <see cref="LeftToTheServer" />, and refuses nothing the server takes: every cell of
/// <see cref="TakenGrid" /> against the server's word in <c>TakenGrid.txt</c>, without a server.
/// </summary>
[TestClass]
[DoNotParallelize]
public sealed class TakenGridTests
{
    /// <summary>
    /// What the server refuses and the package does not, each with the reason. An entry no cell
    /// needs any more fails.
    /// </summary>
    private static readonly (string Name, Func<string, string, string, string, int, bool> Is, string Reason)[] LeftToTheServer =
    [
        ("a computed column's type", (type, option, kind, with, message) => option is "computed" or "persisted" && message is 1919 or 1977 or 1978 or 1999
                                                                             // The column it is computed from is one of the type, which rules out the option by itself.
                                                                             && !(with is "online" && kind is "clustered" or "unique clustered" && type is "text" or "ntext" or "image"),
            "The model writes no type for a computed column, and the server gives it its expression's, which may be one it takes (#405)."),
        ("a computed column that is imprecise", (_, option, _, _, message) => option is "computed" && message is 2799,
            "The same: what an expression is to the server, precise or not, no model says."),
    ];

    // The finding that is about what the server's message is about; there may be others beside it.
    private static string IdOf(int message) => message switch
    {
        402 or 403 or 10609 or 10619 => FilterNotTaken.DiagnosticId,
        1919 or 1977 or 1978         => KeyNotTaken.DiagnosticId,
        1999                         => CarriedColumnNotTaken.DiagnosticId,
        2725 or 10622                => OptionNotTaken.DiagnosticId,
        _                            => throw new AssertFailedException($"Which finding is Msg {message}?"),
    };

    [TestMethod]
    public void The_package_refuses_what_the_server_refuses_and_nothing_it_takes()
    {
        var answers = TakenGrid.Answers.Read(File.ReadAllText(TakenGrid.Path));
        List<string> wrong = [];
        HashSet<string> needed = [];
        int refused = 0, taken = 0;

        for (var type = 0; type < TakenGrid.Types.Length; type++)
        for (var option = 0; option < TakenGrid.Options.Length; option++)
        {
            if (!answers.HasTable(type, option)) continue;

            foreach (var kind in TakenGrid.Kinds)
            foreach (var with in TakenGrid.With)
            {
                var (mapped, name) = (TakenGrid.Types[type], TakenGrid.Options[option]);
                using var context = mapped.Of(name, kind, with);
                var said = TakenGrid.Said(context);
                var cell = $"{mapped.Type} {name}, {kind}{(with is "" ? "" : $" [{with}]")}";

                if (answers.Of(type, option, kind, with) is not { } message)
                {
                    taken++;
                    if (said is not "") wrong.Add($"{cell}: the server takes it, and the package says {said}");
                    continue;
                }

                refused++;
                var left = LeftToTheServer.Where(entry => entry.Is(mapped.Type, name, kind, with, message)).Select(entry => entry.Name).ToList();
                if (said is "" && left.Count == 0) wrong.Add($"{cell}: the server refuses it (Msg {message}), and the package says nothing");
                // A computed key is the server's to judge, and what the package says there is of the
                // column it is computed from, which is one of the type as well.
                var computedKey = name is "computed" or "persisted" && message is 1919 or 1977 or 1978;
                if (said is not "" && !computedKey && !said.Contains(IdOf(message), StringComparison.Ordinal))
                    wrong.Add($"{cell}: the server refuses it (Msg {message}), and the package says {said}");
                if (said is not "" && left.Count > 0) wrong.Add($"{cell}: the package says {said}, and the cell is left to the server by '{left[0]}'");
                if (said is "") needed.UnionWith(left);
            }
        }

        Assert.AreEqual(0, wrong.Count, $"{wrong.Count} cells of {refused} the server refuses and {taken} it takes:\n{string.Join("\n", wrong.Take(80))}");
        Assert.IsGreaterThan(500, refused, "The premise: the server refuses much of this.");
        Assert.IsGreaterThan(2000, taken, "The premise: the server takes more of it.");
        CollectionAssert.AreEquivalent(LeftToTheServer.Select(entry => entry.Name).ToList(), needed.ToList(), "Each entry is needed by a cell.");
    }
}
