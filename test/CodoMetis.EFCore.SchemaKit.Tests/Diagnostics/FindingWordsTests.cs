using CodoMetis.EFCore.SchemaKit.Tests.Harness;
using CodoMetis.EFCore.SchemaKit.Tests.Migrations;

namespace CodoMetis.EFCore.SchemaKit.Tests.Diagnostics;

/// <summary>The words of the kernel's findings (#653). Each package's are held in its own tests.</summary>
[TestClass]
public sealed class FindingWordsTests
{
    /// <summary>
    /// One thing has one name and one format in the details of every kind the kernel has, on a real
    /// finding of each. A kind that is added needs a model here.
    /// </summary>
    [TestMethod]
    public void Every_finding_names_a_thing_by_one_word_and_in_one_format()
        => FindingWords.Hold(typeof(SchemaDiagnostic).Assembly, [.. RefusalTableTests.RefusedModels, .. WaysOutTests.Out.RefusedModels]);
}
