using CodoMetis.EFCore.SchemaKit.Tests.Harness;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations.Operations;

namespace CodoMetis.EFCore.SchemaKit.Tests.Conventions;

/// <summary>
/// The kernel names no operation type of a provider that has a package (#116, #377). What such an
/// operation does is its package's dialect's to say, where it is held against the provider's
/// generator; a name of one in the kernel is a copy of a rule that is not the kernel's, which
/// nothing there holds to the provider.
/// </summary>
/// <remarks>
/// The types are read from the providers' assemblies, so one a provider gains is looked for too.
/// SQLite brings none. What the kernel still holds of SQLite's, the rebuild of a table and the
/// provider's name, leaves with SQLite's first object, and the test for no provider at all with it.
/// </remarks>
[TestClass]
public sealed class ProviderOperationConventionTests
{
    private static readonly string KernelSource = Path.Combine(RepositoryLayout.Source, "CodoMetis.EFCore.SchemaKit") + Path.DirectorySeparatorChar;

    private static List<string> KernelFiles()
        => [.. RepositoryLayout.Files().Where(file => file.StartsWith(KernelSource, StringComparison.Ordinal) && file.EndsWith(".cs", StringComparison.Ordinal))];

    private static List<string> OperationTypesOf(System.Reflection.Assembly provider)
        => [.. provider.GetTypes()
            .Where(type => !type.IsAbstract && typeof(MigrationOperation).IsAssignableFrom(type))
            .Select(type => type.Name)
            .Order(StringComparer.Ordinal)];

    public static IEnumerable<object[]> Providers =>
    [
        ["SQL Server", typeof(SqlServerDbContextOptionsBuilder).Assembly],
        ["Npgsql", typeof(Npgsql.EntityFrameworkCore.PostgreSQL.Infrastructure.NpgsqlDbContextOptionsBuilder).Assembly],
    ];

    [TestMethod, DynamicData(nameof(Providers))]
    public void No_file_of_the_kernel_names_an_operation_type_of(string provider, System.Reflection.Assembly assembly)
    {
        var types = OperationTypesOf(assembly);
        Assert.IsGreaterThanOrEqualTo(2, types.Count, $"The operation types of {provider}'s provider were not found, so nothing was looked for.");

        var files = KernelFiles();
        Assert.IsGreaterThan(40, files.Count, "Found almost no source of the kernel: the check below would pass on nothing.");

        var named = files
            .SelectMany(file => types.Where(type => File.ReadAllText(file).Contains(type, StringComparison.Ordinal))
                .Select(type => $"{RepositoryLayout.Relative(file)} names {type}"))
            .ToList();

        Assert.AreEqual(
            0, named.Count,
            $"What an operation of {provider}'s does is its package's dialect's to say (EffectOf), held against the generator there:\n"
            + string.Join("\n", named));
    }
}
