using System.Diagnostics;
using System.Reflection;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;

namespace SchemaKit.ApiProbes.Probes;

/// <summary>
/// "Does not compile" is a claim about a compiler, and the one that counts is the one a consumer
/// has: the released SDK's (#15). The probes drove a build of Roslyn pinned by its version until
/// then, the compiler of a release candidate, and nothing said so once the SDK had moved on.
/// </summary>
[TestClass]
public sealed class SdkCompilerTests
{
    /// <summary>
    /// Asked of the assemblies that are loaded, not of the project file: a package that brings a
    /// Roslyn of its own takes the place of a reference without an error. The version read is the
    /// product's, which has the commit in it; the assembly's own, <c>5.12.0.0</c>, is the same for
    /// every build of a minor.
    /// </summary>
    [TestMethod]
    [DataRow(typeof(Compilation))]
    [DataRow(typeof(CSharpCompilation))]
    public void The_probes_are_compiled_by_the_compiler_of_the_SDK(Type type)
    {
        var folder = typeof(SdkCompilerTests).Assembly.GetCustomAttributes<AssemblyMetadataAttribute>().Single(a => a.Key == "SdkCompilerFolder").Value;
        Assert.IsFalse(string.IsNullOrEmpty(folder), "The build did not say where the SDK's compiler is.");

        var loaded = type.Assembly.Location;
        var sdk = Path.Combine(folder, Path.GetFileName(loaded));

        Assert.AreEqual(ProductVersion(sdk), ProductVersion(loaded), $"The probes run {loaded}, and the SDK compiles with {Path.GetFullPath(sdk)}.");

        static string ProductVersion(string path)
            => FileVersionInfo.GetVersionInfo(path).ProductVersion is { Length: > 0 } version ? version : throw new InvalidOperationException($"{path} states no version.");
    }
}
