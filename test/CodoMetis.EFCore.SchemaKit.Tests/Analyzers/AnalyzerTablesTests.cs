using CodoMetis.EFCore.SchemaKit.Analyzers;
using CodoMetis.EFCore.SchemaKit.Tests.Harness;
using CodoMetis.EFCore.SchemaKit.Translation.Internal;

namespace CodoMetis.EFCore.SchemaKit.Tests.Analyzers;

/// <summary>
/// The analyzer cannot load the kernel (Visual Studio runs it on .NET Framework), so it carries the
/// translator's tables as text. The text is written from the runtime tables here, and a difference
/// fails with the text to put in its place: the runtime tables stay the one source.
/// </summary>
[TestClass]
public sealed class AnalyzerTablesTests
{
    [TestMethod]
    public void The_analyzers_silent_conversions_are_the_translators()
    {
        var expected = Conversions.SilentConversions.Select(c => $"{c.From.FullName} {c.To.FullName}").Order(StringComparer.Ordinal).ToList();
        var carried = TypeRules.SilentConversions.Select(c => $"{c.From} {c.To}").Order(StringComparer.Ordinal).ToList();

        CollectionAssert.AreEqual(expected, carried,
            "analyzers/CodoMetis.EFCore.SchemaKit.Analyzers/Tables/SilentConversions.txt differs from Conversions.SilentConversions. Its lines should be:\n"
            + string.Join("\n", expected));
    }

    [TestMethod]
    public void The_table_file_is_tracked_and_holds_what_the_analyzer_reads()
    {
        var file = Path.Combine(RepositoryLayout.Root, "analyzers", "CodoMetis.EFCore.SchemaKit.Analyzers", "Tables", "SilentConversions.txt");
        var lines = File.ReadAllLines(file).Where(l => l.Length > 0 && l[0] != '#').ToList();

        CollectionAssert.AreEqual(lines, TypeRules.SilentConversions.Select(c => $"{c.From} {c.To}").ToList());
    }
}
