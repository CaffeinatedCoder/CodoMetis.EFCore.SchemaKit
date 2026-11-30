using System.Reflection;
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

    [TestMethod]
    public void The_analyzers_spelling_tables_are_the_PostgreSQL_spellings()
    {
        var spelling = Shipped.Spelling;
        var expected = spelling.Methods.Keys.Select(Id)
            .Concat(spelling.Members.Keys.Select(Id))
            .Concat(spelling.LiteralTypes.Select(type => "T:" + type.FullName))
            .Order(StringComparer.Ordinal).ToList();
        var carried = Spelling.Of(spelling.Provider)?.Ids.ToList();

        Assert.IsNotNull(carried, $"The analyzer has no table Spelling.{spelling.Provider}.txt.");
        CollectionAssert.AreEqual(expected, carried,
            $"analyzers/CodoMetis.EFCore.SchemaKit.Analyzers/Tables/Spelling.{spelling.Provider}.txt differs from the spelling's tables. Its lines should be:\n"
            + string.Join("\n", expected));
    }

    [TestMethod]
    public void The_analyzers_nullable_members_are_the_translators()
    {
        var expected = LambdaTranslator.NullableMembers.Keys.Order(StringComparer.Ordinal).ToList();
        CollectionAssert.AreEqual(expected, Spelling.NullableMembers.ToList(),
            "analyzers/CodoMetis.EFCore.SchemaKit.Analyzers/Tables/NullableMembers.txt differs from LambdaTranslator.NullableMembers. Its lines should be:\n"
            + string.Join("\n", expected));
    }

    // A documentation-comment id, as Roslyn's GetDocumentationCommentId writes it for the members a
    // spelling can have: no generics, and no parentheses for a method without parameters.
    private static string Id(MemberInfo member) => member switch
    {
        MethodInfo method => $"M:{method.DeclaringType!.FullName}.{method.Name}"
                             + (method.GetParameters() is { Length: > 0 } parameters ? $"({string.Join(",", parameters.Select(p => p.ParameterType.FullName))})" : ""),
        PropertyInfo property => $"P:{property.DeclaringType!.FullName}.{property.Name}",
        _ => throw new NotSupportedException($"A spelling's member {member} is neither a method nor a property."),
    };
}
