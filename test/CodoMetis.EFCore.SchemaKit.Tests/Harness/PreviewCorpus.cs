using System.Text.RegularExpressions;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Metadata;
using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.EntityFrameworkCore.Migrations.Operations;

namespace CodoMetis.EFCore.SchemaKit.Tests.Harness;

/// <summary>
/// The snapshots the published versions of a package wrote (<c>test/Fixtures/Previews</c>, #545),
/// each the file that version's own package scaffolded for one model with every kind of
/// declaration, compiled as it is checked in. What a project holds that scaffolded with a preview
/// is no snapshot this version writes, and only its own file says what is in it.
/// </summary>
internal sealed partial class PreviewCorpus(
    string package,
    Action<DbContextOptionsBuilder<ModelOf>> provider,
    Action<ModelBuilder> tables,
    Action<ModelBuilder, string> build)
{
    /// <summary>The versions there is a file of, oldest first: what git tracks, as every test that reads the repository does.</summary>
    public IReadOnlyList<string> Versions { get; } =
        [.. RepositoryLayout.Files()
            .Select(RepositoryLayout.Relative)
            .Where(file => file.StartsWith($"test/Fixtures/Previews/{package}/", StringComparison.Ordinal) && file.Count(ch => ch == '/') == 4 && file.EndsWith(".cs", StringComparison.Ordinal))
            .Select(file => Path.GetFileNameWithoutExtension(file))
            .OrderBy(ReleaseVersion.Parse)];

    /// <summary>
    /// The versions of the changelog from <paramref name="first" /> on that are older than the one
    /// being prepared. Each of them is published: the next version is opened once one is.
    /// </summary>
    public static IReadOnlyList<string> Published(string first)
        => [.. Heading().Matches(File.ReadAllText(RepositoryLayout.Changelog))
            .Select(heading => ReleaseVersion.Parse(heading.Groups[1].Value))
            .Where(version => version >= ReleaseVersion.Parse(first) && version < RepositoryLayout.ShippedVersion)
            .Order()
            .Select(version => version.ToString())];

    [GeneratedRegex($@"^## \[({ReleaseVersion.Pattern})\]", RegexOptions.Multiline)]
    private static partial Regex Heading();

    public IModel Read(string version)
        => Snapshots.Compile(File.ReadAllText(Path.Combine(RepositoryLayout.Root, "test", "Fixtures", "Previews", package, version + ".cs")));

    /// <summary>How many declarations of each kind the file holds, by owner and kind.</summary>
    public Dictionary<string, int> Held(string version)
    {
        var model = Read(version);
        return model.GetAnnotations().Concat(model.GetEntityTypes().SelectMany(entity => entity.GetAnnotations()))
            .Select(annotation => (Name: annotation.Name.Split(':'), annotation.Value))
            .Where(annotation => annotation.Name is ["CodoMetis", _, _])
            .GroupBy(annotation => $"{annotation.Name[1]} {Kind().Match((string)annotation.Value!).Groups[1].Value}")
            .ToDictionary(kind => kind.Key, kind => kind.Count(), StringComparer.Ordinal);
    }

    [GeneratedRegex("""^\{"\$kind":"([^"]+)""")]
    private static partial Regex Kind();

    /// <summary>
    /// Every object taken out of the model: Up drops each and does nothing else, and Down creates
    /// each with the statement this version writes for the declaration, whatever version stored it.
    /// </summary>
    /// <param name="version">The version whose snapshot the project holds.</param>
    /// <param name="rebuilt">The names of the objects this version declares otherwise.</param>
    public void Everything_taken_out(string version, params string[] rebuilt)
    {
        using var without = Leaving.Context(provider, tables);
        var answers = Leaving.Ask(without, Read(version));
        foreach (var answer in answers) Assert.IsNull(answer.Refusal, $"{version}, {answer.Way}: {answer.Refusal}");

        var (up, down) = (Statements(answers[0].Operations), Statements(answers[1].Operations));
        using var here = Leaving.Context(provider, model => build(model, version));
        var created = Statements(here.GetService<IMigrationsModelDiffer>().GetDifferences(Leaving.Own(without), Leaving.Own(here)));

        CollectionAssert.AreEquivalent(
            created.Where(statement => !rebuilt.Any(statement.Contains)).ToList(),
            down.Where(statement => !rebuilt.Any(statement.Contains)).ToList(),
            version);
        Assert.HasCount(created.Count, down, version);

        // An extension is ensured and never dropped, so it is in Down alone.
        Assert.HasCount(down.Count(statement => !statement.Contains("IF NOT EXISTS", StringComparison.Ordinal)), up, string.Join("\n", up));
        foreach (var statement in up) StringAssert.Contains(statement, "DROP ", version);

        // And as `dotnet ef` asks it: the migration itself, and whether the model has changes.
        var migration = Leaving.MigrationsAdd(provider, Read(version), tables);
        Assert.HasCount(up.Count + down.Count, SqlCall().Matches(migration), migration);
        var (snapshot, differ) = (Leaving.Prepared(without, Read(version)), without.GetService<IMigrationsModelDiffer>());
        Assert.IsTrue(differ.HasDifferences(snapshot, Leaving.Own(without)), version);
        Assert.IsTrue(differ.HasDifferences(Leaving.Own(without), snapshot), version);
    }

    [GeneratedRegex(@"migrationBuilder\.Sql\(")]
    private static partial Regex SqlCall();

    /// <summary>The same model declared with this version: the operations between it and the snapshot, up and down.</summary>
    public (IReadOnlyList<string> Up, IReadOnlyList<string> Down) Declared_here(string version)
    {
        using var here = Leaving.Context(provider, model => build(model, version));
        var answers = Leaving.Ask(here, Read(version));
        foreach (var answer in answers) Assert.IsNull(answer.Refusal, $"{version}, {answer.Way}: {answer.Refusal}");
        return (answers[0].Shape, answers[1].Shape);
    }

    private static List<string> Statements(IReadOnlyList<MigrationOperation> operations)
    {
        CollectionAssert.AllItemsAreInstancesOfType(operations.ToList(), typeof(SqlOperation));
        return [.. operations.Cast<SqlOperation>().Select(operation => operation.Sql)];
    }
}
