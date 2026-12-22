using CodoMetis.EFCore.SchemaKit.Tests.Harness;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Design;
using Microsoft.EntityFrameworkCore.Design.Internal;
using Microsoft.EntityFrameworkCore.Migrations.Design;
using Microsoft.EntityFrameworkCore.Migrations.Operations;
using Microsoft.Extensions.DependencyInjection;

namespace CodoMetis.EFCore.SchemaKit.Tests.Migrations;

/// <summary>
/// A statement of SchemaKit's is a <c>SqlOperation</c>, and EF Core writes its SQL into the
/// migration as a string literal of C#. Which characters that literal does not carry is EF Core's
/// answer, and it is asked for each one (#541).
/// </summary>
[TestClass]
public sealed class MigrationCodeTests
{
    /// <summary>A context of the provider, for its design-time services alone.</summary>
    public sealed class Plain(DbContextOptions<Plain> options) : DbContext(options);

    /// <summary>
    /// The three characters that end a line of C# and are neither a carriage return nor a line feed
    /// are written as they are, and the code does not compile. Every other code unit is in the
    /// compiled literal as it was in the SQL. It fails when EF Core writes one otherwise: the rule
    /// for such a character goes then.
    /// </summary>
    [TestMethod, DataRow(Provider.Npgsql), DataRow(Provider.SqlServer), DataRow(Provider.Sqlite)]
    public void The_code_of_a_migration_carries_every_character_but_three(Provider provider)
    {
        using var context = new Plain(new DbContextOptionsBuilder<Plain>().UseProvider(provider).Options);
        var generator = new DesignTimeServicesBuilder(typeof(MigrationCodeTests).Assembly, typeof(MigrationCodeTests).Assembly, new OperationReporter(handler: null), [])
            .Build(context)
            .GetRequiredService<IMigrationsCodeGeneratorSelector>()
            .Select(language: null);

        string? Literal(string sql)
        {
            var tree = CSharpSyntaxTree.ParseText(generator.GenerateMigration("Scaffolded", "Next", [new SqlOperation { Sql = sql }], []));
            return tree.GetDiagnostics().Any(diagnostic => diagnostic.Severity == DiagnosticSeverity.Error)
                ? null
                : tree.GetRoot().DescendantTokens().Single(token => token.IsKind(SyntaxKind.StringLiteralToken)).ValueText;
        }

        // Many in one statement, and one by one where they do not come back.
        List<string> lost = [];
        foreach (var block in Enumerable.Range(0, char.MaxValue + 1).Select(unit => (char)unit).Chunk(256))
        {
            var sql = "a" + string.Join("b", block) + "c";
            if (Literal(sql) == sql) continue;
            lost.AddRange(block.Where(unit => Literal($"a{unit}b") != $"a{unit}b").Select(unit => $"U+{(int)unit:X4}"));
        }

        CollectionAssert.AreEqual(new[] { "U+0085", "U+2028", "U+2029" }, lost);
    }
}
