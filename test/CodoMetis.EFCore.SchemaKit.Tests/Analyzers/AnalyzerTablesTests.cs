using System.Reflection;
using CodoMetis.EFCore.SchemaKit.Analyzers;
using CodoMetis.EFCore.SchemaKit.Tests.Harness;
using CodoMetis.EFCore.SchemaKit.Translation.Internal;
using Microsoft.CodeAnalysis;

namespace CodoMetis.EFCore.SchemaKit.Tests.Analyzers;

/// <summary>
/// The analyzer cannot load the kernel (Visual Studio runs it on .NET Framework), so it carries the
/// translator's tables as text. The text is written from the runtime tables here, and a difference
/// fails with the text to put in its place: the runtime tables stay the one source.
/// </summary>
[TestClass]
public sealed class AnalyzerTablesTests
{
    /// <summary>
    /// Every rule of the analyzer, by id, category and severity (#654). Each is an error: what a rule
    /// reports is refused by the translator too, and as a warning the build would go through. The
    /// first has three descriptors, one for each way out its message names.
    /// </summary>
    [TestMethod]
    public void Every_rule_of_the_analyzer_has_the_id_the_category_and_the_severity_written_out()
    {
        string[] rules =
        [
            "SK2001 SchemaKit.Declaration Error", "SK2001 SchemaKit.Declaration Error", "SK2001 SchemaKit.Declaration Error", "SK2001 SchemaKit.Declaration Error",
            "SK2001 SchemaKit.Declaration Error", "SK2001 SchemaKit.Declaration Error",
            "SK2002 SchemaKit.Declaration Error",
            "SK2003 SchemaKit.Declaration Error",
            "SK2004 SchemaKit.Declaration Error",
            "SK2005 SchemaKit.Declaration Error",
            "SK2006 SchemaKit.Declaration Error", "SK2006 SchemaKit.Declaration Error",
            "SK2007 SchemaKit.Declaration Error",
            "SK2008 SchemaKit.Declaration Error",
            "SK2009 SchemaKit.Declaration Error",
            "SK2010 SchemaKit.Declaration Error",
            "SK2011 SchemaKit.Declaration Error",
            "SK2012 SchemaKit.Declaration Error",
            "SK2013 SchemaKit.Declaration Error",
            "SK2014 SchemaKit.Declaration Error",
            "SK2015 SchemaKit.Declaration Error",
            "SK2016 SchemaKit.Declaration Error",
            "SK2017 SchemaKit.Declaration Error",
            "SK2018 SchemaKit.Declaration Error",
            "SK2019 SchemaKit.Declaration Error", "SK2019 SchemaKit.Declaration Error",
        ];
        var descriptors = typeof(Descriptors).GetFields(BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static)
            .Where(field => field.FieldType == typeof(DiagnosticDescriptor)).Select(field => (DiagnosticDescriptor)field.GetValue(null)!).ToList();

        Assert.AreEqual(string.Join("\n", rules), string.Join("\n", descriptors.Select(Rule).Order(StringComparer.Ordinal)));

        // The compiler asks for these alone: a rule that is not among them reports nothing.
        CollectionAssert.AreEquivalent(descriptors, new DeclarationLambdaAnalyzer().SupportedDiagnostics);

        static string Rule(DiagnosticDescriptor rule) => $"{rule.Id} {rule.Category} {rule.DefaultSeverity}{(rule.IsEnabledByDefault ? "" : ", off")}";
    }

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

    /// <summary>Each package's spelling, as it ships, by the provider its marker names.</summary>
    private static SqlSpelling SpellingOf(string provider) => provider switch
    {
        "PostgreSQL" => Shipped.Spelling,
        "SQL Server" => CodoMetis.EFCore.SchemaKit.SqlServer.SqlServerSchema.Spelling,
        _ => throw new ArgumentOutOfRangeException(nameof(provider), provider, "No package ships a spelling of this provider."),
    };

    [TestMethod]
    [DataRow("PostgreSQL", "Spelling.PostgreSQL.txt")]
    [DataRow("SQL Server", "Spelling.SqlServer.txt")]
    public void The_analyzers_spelling_table_is_the_packages_spelling(string provider, string file)
    {
        var spelling = SpellingOf(provider);
        Assert.AreEqual(provider, spelling.Provider, "The marker names the spelling by its provider.");

        var expected = spelling.Methods.Keys.Select(Id)
            .Concat(spelling.Members.Keys.Select(Id))
            .Concat(spelling.LiteralTypes.Select(type => "T:" + type.FullName))
            .Concat(new object[] { double.NaN, float.NaN }.Where(number => !HasALiteral(spelling, number)).Select(number => "F:" + number.GetType().FullName))
            .Order(StringComparer.Ordinal).ToList();
        var carried = Spelling.Of(spelling.Provider)?.Ids.ToList();

        Assert.IsNotNull(carried, $"The analyzer has no table {file}.");
        CollectionAssert.AreEqual(expected, carried,
            $"analyzers/CodoMetis.EFCore.SchemaKit.Analyzers/Tables/{file} differs from the spelling's tables. Its lines should be:\n"
            + string.Join("\n", expected));

        // The file is the one the analyzer read: tracked, under the name the provider's has without its blanks.
        var tracked = Path.Combine(RepositoryLayout.Root, "analyzers", "CodoMetis.EFCore.SchemaKit.Analyzers", "Tables", file);
        CollectionAssert.AreEqual(expected, File.ReadAllLines(tracked).Where(line => line.Length > 0 && line[0] != '#').ToList());
    }

    /// <summary>
    /// The two tables are two: a value of a type one spelling writes a literal of and the other
    /// does not is reported under the one marker alone. Without this a table copied from the
    /// other provider's would pass the test above for neither.
    /// </summary>
    [TestMethod]
    public void The_spellings_of_two_providers_differ_and_so_do_their_tables()
    {
        var postgres = Spelling.Of("PostgreSQL")!;
        var sqlServer = Spelling.Of("SQL Server")!;

        CollectionAssert.Contains(postgres.LiteralTypes.ToList(), "T:System.UInt16");
        CollectionAssert.DoesNotContain(sqlServer.LiteralTypes.ToList(), "T:System.UInt16");
        CollectionAssert.AreEquivalent(postgres.Methods.ToList(), sqlServer.Methods.ToList(), "The two spell the same methods today; this line goes when one of them spells another.");
        Assert.IsNull(Spelling.Of("SQLite"), "A provider nobody ships a spelling for has no table.");
    }

    [TestMethod]
    public void The_analyzers_nullable_members_are_the_translators()
    {
        var expected = LambdaTranslator.NullableMembers.Keys.Order(StringComparer.Ordinal).ToList();
        CollectionAssert.AreEqual(expected, Spelling.NullableMembers.ToList(),
            "analyzers/CodoMetis.EFCore.SchemaKit.Analyzers/Tables/NullableMembers.txt differs from LambdaTranslator.NullableMembers. Its lines should be:\n"
            + string.Join("\n", expected));
    }

    private static bool HasALiteral(SqlSpelling spelling, object value)
    {
        try
        {
            _ = spelling.Literal(value);
            return true;
        }
        catch (NotSupportedException)
        {
            return false;
        }
    }

    [TestMethod]
    public void The_analyzers_exact_widenings_are_the_translators()
    {
        var expected = Conversions.ExactWidenings.Select(c => $"{c.From.FullName} {c.To.FullName}").Order(StringComparer.Ordinal).ToList();
        CollectionAssert.AreEqual(expected, TypeRules.ExactWidenings.Select(c => $"{c.From} {c.To}").ToList(),
            "analyzers/CodoMetis.EFCore.SchemaKit.Analyzers/Tables/ExactWidenings.txt differs from Conversions.ExactWidenings. Its lines should be:\n"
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
