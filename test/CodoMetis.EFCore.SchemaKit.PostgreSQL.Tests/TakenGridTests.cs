using CodoMetis.EFCore.SchemaKit.PostgreSQL.Tests.Harness;

namespace CodoMetis.EFCore.SchemaKit.PostgreSQL.Tests;

/// <summary>
/// The diff passes nothing the server refuses for a column's type or option (#560), but for what
/// is on <see cref="LeftToTheServer" />, and refuses nothing the server takes: every cell of
/// <see cref="TakenGrid" /> against the word of PostgreSQL 16 and 18, without a server.
/// </summary>
[TestClass]
public sealed class TakenGridTests
{
    /// <summary>
    /// What the server refuses and the package does not, each with the reason. An entry no cell
    /// needs any more fails.
    /// </summary>
    private static readonly (string Name, Func<string, string, string, string, bool> Is, string Reason)[] LeftToTheServer =
    [
        ("an unchecked operator", (_, _, kind, state) => kind is "exclusion &&" or "spgist exclusion &&" && state is not "0A000",
            "pg.Overlaps takes a range and a multirange alone. Over any other type the operator came through WithUncheckedOperator, which leaves it to the server by its name."),
        ("a comparison the type does not have", (_, _, kind, state) => kind is "where equal" && state is "42883",
            "The query the lambda is written for fails the same way."),
        ("SK4006, to be confirmed", (_, _, kind, state) => kind is not ("where equal" or "exclusion &&" or "spgist exclusion &&") && state is not "0A000", "#560, rows 2 to 5 and 7."),
        ("SK4007, to be confirmed", (_, option, _, state) => option is "virtual" && state is "0A000", "#560, row 1."),
    ];

    [TestMethod]
    public void The_package_refuses_what_the_server_refuses_and_nothing_it_takes()
    {
        var answers = TakenGrid.Majors.ToDictionary(major => major, TakenGrid.Answers.Read);
        List<string> wrong = [];
        HashSet<string> needed = [];
        int refused = 0, taken = 0;

        foreach (var mapped in TakenGrid.Types)
        foreach (var option in TakenGrid.Options)
        foreach (var (kind, declared) in TakenGrid.Kinds)
        {
            var asked = answers.Where(major => major.Value.HasTable(mapped.Type, option)).ToDictionary(major => major.Key, major => major.Value.Of(mapped.Type, option, kind));
            if (asked.Count == 0) continue;

            using var context = mapped.Of(option, declared());
            var said = TakenGrid.Said(context);

            foreach (var (major, state) in asked)
            {
                var cell = $"{mapped.Type} {option}, {kind}, PostgreSQL {major}";
                if (state is null)
                {
                    taken++;
                    if (said is not "") wrong.Add($"{cell}: the server takes it, and the package says {said}");
                    continue;
                }

                refused++;
                var left = LeftToTheServer.Where(entry => entry.Is(mapped.Type, option, kind, state)).Select(entry => entry.Name).ToList();
                if (said is "" && left.Count == 0) wrong.Add($"{cell}: the server refuses it ({state}), and the package says nothing");
                if (said is not "" && left.Count > 0) wrong.Add($"{cell}: the package says {said}, and the cell is left to the server by '{left[0]}'");
                if (said is "") needed.UnionWith(left);
            }
        }

        Assert.AreEqual(0, wrong.Count, $"{wrong.Count} cells of {refused} the server refuses and {taken} it takes:\n{string.Join("\n", wrong.Take(80))}");
        Assert.IsGreaterThan(1000, refused, "The premise: the server refuses much of this.");
        Assert.IsGreaterThan(2000, taken, "The premise: the server takes more of it.");
        CollectionAssert.AreEquivalent(LeftToTheServer.Select(entry => entry.Name).ToList(), needed.ToList(), "Each entry is needed by a cell.");
    }
}
