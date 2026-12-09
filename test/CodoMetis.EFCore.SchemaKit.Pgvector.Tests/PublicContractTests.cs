using System.Runtime.CompilerServices;
using CodoMetis.EFCore.SchemaKit.Pgvector.Tests.Hnsw;
using CodoMetis.EFCore.SchemaKit.PostgreSQL;

namespace CodoMetis.EFCore.SchemaKit.Pgvector.Tests;

/// <summary>
/// The point of the project: the satellite is written against what the kernel and the PostgreSQL
/// package make public, as a package outside the repository has to write one.
/// </summary>
[TestClass]
public sealed class PublicContractTests
{
    [TestMethod]
    public void Neither_package_grants_this_assembly_its_internals()
    {
        var self = typeof(HnswContributor).Assembly.GetName().Name!;

        foreach (var assembly in new[] { typeof(SchemaContributorDependencies).Assembly, typeof(PgSchema).Assembly })
        {
            var granted = assembly.GetCustomAttributes(typeof(InternalsVisibleToAttribute), inherit: false)
                .Cast<InternalsVisibleToAttribute>()
                .Select(attribute => attribute.AssemblyName.Split(',')[0])
                .ToList();

            CollectionAssert.DoesNotContain(granted, self, $"{assembly.GetName().Name} grants {self} its internals.");
        }
    }
}
