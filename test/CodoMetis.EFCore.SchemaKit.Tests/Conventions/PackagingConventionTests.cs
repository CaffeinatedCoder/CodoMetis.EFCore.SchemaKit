using System.Diagnostics;
using System.IO.Compression;
using System.Reflection.Metadata;
using System.Text;
using System.Text.RegularExpressions;
using System.Xml.Linq;
using CodoMetis.EFCore.SchemaKit.Tests.Harness;

namespace CodoMetis.EFCore.SchemaKit.Tests.Conventions;

/// <summary>
/// What a package has to carry, read from the packed <c>.nupkg</c> and not from the project file.
/// None of it shows at compile time or in any other test: a package without its README, without
/// symbols, or with the kernel as a lower bound builds, restores and installs.
/// </summary>
/// <remarks>
/// <para>
/// Every project under <c>src/</c> is packed once, in Release, into a temporary folder with its
/// own <c>bin</c> and <c>obj</c>, under a version no release has (<c>….packcheck</c>). Nothing is
/// written to the checkout or to the global packages folder, and nothing is restored from what was
/// packed.
/// </para>
/// <para>
/// With <c>SCHEMAKIT_PACKAGES</c> set to a folder, nothing is packed and the packages in that folder
/// are read instead, at the version <c>Directory.Build.props</c> states. The release workflow sets
/// it to what it is about to publish, so the packages checked are the packages pushed.
/// </para>
/// </remarks>
[TestClass]
public sealed class PackagingConventionTests
{
    private const string Kernel = "CodoMetis.EFCore.SchemaKit";
    private const string Framework = "net11.0";

    // Stated here and not read from Directory.Build.props: read from there, a wrong value would be
    // compared with itself. The repository is also what the trusted-publishing policy names.
    private const string License = "MIT";
    private const string Repository = "https://github.com/CaffeinatedCoder/CodoMetis.EFCore.SchemaKit";

    /// <summary>The custom debug information Source Link is stored under in a portable PDB.</summary>
    private static readonly Guid SourceLinkKind = new("CC110556-A091-4D38-9FEC-25AB9A351A6A");

    private static readonly Lazy<PackOutput> Output = new(Pack);

    private static string? temporary;

    private sealed record PackOutput(string Folder, string Version);

    /// <summary>The package ids: one per project file under <c>src/</c>, which is named after its id.</summary>
    private static IReadOnlyList<string> PackageIds { get; } =
    [
        .. Directory.EnumerateFiles(RepositoryLayout.Source, "*.csproj", SearchOption.AllDirectories)
            .Where(f => !f.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}")
                        && !f.Contains($"{Path.DirectorySeparatorChar}bin{Path.DirectorySeparatorChar}"))
            .Select(Path.GetFileNameWithoutExtension)
            .Order(StringComparer.Ordinal)!,
    ];

    private static XDocument BuildProps => XDocument.Load(Path.Combine(RepositoryLayout.Root, "Directory.Build.props"));

    private static string Declared(string property)
        => BuildProps.Descendants(property).Single().Value;

    [ClassCleanup]
    public static void Cleanup()
    {
        if (temporary is not null && Directory.Exists(temporary))
            Directory.Delete(temporary, recursive: true);
    }

    [TestMethod(DisplayName = "The three shipping projects are found under src/ and each has its package")]
    public void Every_shipping_project_is_packed()
    {
        // The discovery itself: restructure src/ and every test below would pass on an empty list.
        CollectionAssert.AreEqual(new[] { Kernel, $"{Kernel}.PostgreSQL", $"{Kernel}.SqlServer" }, PackageIds.ToList());

        foreach (var id in PackageIds)
            Assert.IsTrue(File.Exists(PackagePath(id, ".nupkg")), $"No {Path.GetFileName(PackagePath(id, ".nupkg"))} in {Output.Value.Folder}.");
    }

    [TestMethod(DisplayName = "A package depends on another SchemaKit package at exactly its own version")]
    public void The_kernel_dependency_is_exact()
    {
        var version = Output.Value.Version;
        var found = 0;

        foreach (var id in PackageIds)
        foreach (var dependency in Dependencies(Nuspec(id)).Where(d => PackageIds.Contains(d.Id)))
        {
            found++;
            Assert.AreEqual(
                $"[{version}]",
                dependency.Version,
                $"{id} depends on {dependency.Id} as '{dependency.Version}'. A version without brackets is a lower bound: "
                + "a newer kernel restores and builds, and the contract this package calls is not there at run time "
                + "(MissingMethodException). See the target ExactKernelVersion in the PostgreSQL package's project file.");
            Assert.AreEqual(Kernel, dependency.Id, $"{id} depends on {dependency.Id}: a provider's package depends on the kernel and on no other package of SchemaKit.");
        }

        Assert.AreEqual(2, found, "Expected two dependencies between SchemaKit's packages: each provider's package on the kernel.");
    }

    // The packages, written out: every file, and every dependency with its range. Stated here and
    // not read from the project files, which are what a change would take along with it.
    private const string Upstream = "[11.0.0, 12.0.0)";
    private const string Own = "[this version]";

    private static readonly IReadOnlyDictionary<string, (string[] Dependencies, string[] Files, string[] Symbols)> Contents =
        new Dictionary<string, (string[], string[], string[])>
        {
            [Kernel] = (
                [$"Microsoft.EntityFrameworkCore.Relational {Upstream}"],
                ["README.md", "analyzers/dotnet/cs/CodoMetis.EFCore.SchemaKit.Analyzers.dll", $"lib/net11.0/{Kernel}.dll", $"lib/net11.0/{Kernel}.xml"],
                [$"lib/net11.0/{Kernel}.pdb"]),
            [$"{Kernel}.PostgreSQL"] = (
                [$"{Kernel} {Own}", $"Npgsql.EntityFrameworkCore.PostgreSQL {Upstream}"],
                ["README.md", $"lib/net11.0/{Kernel}.PostgreSQL.dll", $"lib/net11.0/{Kernel}.PostgreSQL.xml"],
                [$"lib/net11.0/{Kernel}.PostgreSQL.pdb"]),
            [$"{Kernel}.SqlServer"] = (
                [$"{Kernel} {Own}", $"Microsoft.EntityFrameworkCore.SqlServer {Upstream}"],
                ["README.md", $"lib/net11.0/{Kernel}.SqlServer.dll", $"lib/net11.0/{Kernel}.SqlServer.xml"],
                [$"lib/net11.0/{Kernel}.SqlServer.pdb"]),
        };

    [TestMethod(DisplayName = "Each package has the dependencies it is written to have, each in its range, and no other")]
    public void Each_package_has_its_dependencies_and_no_other()
    {
        foreach (var id in PackageIds)
        {
            var nuspec = Nuspec(id);
            Same(id, "dependencies",
                Contents[id].Dependencies,
                Dependencies(nuspec).Select(d => $"{d.Id} {(d.Version == $"[{Output.Value.Version}]" ? Own : d.Version)}"),
                "A version without brackets is a lower bound and admits the next major of the upstream package, which this one was "
                + "never built against; a further dependency is one every consumer restores.");

            // What a package asks of a consumer's project beside its dependencies.
            var further = nuspec.Descendants().Select(e => e.Name.LocalName)
                .Where(name => name is "frameworkReference" or "frameworkAssembly" or "reference" or "files").Distinct().ToList();
            Assert.AreEqual(0, further.Count, $"{id}'s nuspec has {string.Join(", ", further)}.");
        }
    }

    [TestMethod(DisplayName = "Each package holds the files it is written to hold, and no other")]
    public void Each_package_holds_its_files_and_no_other()
    {
        foreach (var id in PackageIds)
        {
            Same(id, "files", Contents[id].Files, Files(id, ".nupkg"),
                "NuGet copies a file under content/ or contentFiles/ into a consumer's project and imports one under build/ into its build.");
            Same(id, "files of the symbols package", Contents[id].Symbols, Files(id, ".snupkg"), "");
        }
    }

    private static void Same(string id, string what, IEnumerable<string> written, IEnumerable<string> packed, string why)
        => Assert.AreEqual(
            string.Join("\n", written.Order(StringComparer.Ordinal)),
            string.Join("\n", packed.Order(StringComparer.Ordinal)),
            $"{id}: the {what} are not the ones written in this test. {why} A change that is meant goes into the list with it.");

    /// <summary>The files of a package without the four every package of NuGet's format has.</summary>
    private static List<string> Files(string id, string extension)
    {
        using var package = ZipFile.OpenRead(PackagePath(id, extension));
        var entries = package.Entries.Select(e => e.FullName).ToList();
        var format  = entries.Where(name => name is "_rels/.rels" or "[Content_Types].xml" || name == $"{id}.nuspec"
                                            || Regex.IsMatch(name, @"^package/services/metadata/core-properties/[^/]+\.psmdcp$")).ToList();
        Assert.AreEqual(4, format.Count, $"{id}{extension}: the files of the format are {string.Join(", ", format)}.");
        return [.. entries.Except(format)];
    }

    [TestMethod(DisplayName = "The kernel's package carries the analyzer, and no other package does")]
    public void The_analyzer_ships_in_the_kernel_alone()
    {
        const string analyzer = "analyzers/dotnet/cs/CodoMetis.EFCore.SchemaKit.Analyzers.dll";

        foreach (var id in PackageIds)
        {
            using var package = ZipFile.OpenRead(PackagePath(id, ".nupkg"));
            var analyzers = package.Entries.Where(e => e.FullName.StartsWith("analyzers/", StringComparison.Ordinal))
                .Select(e => e.FullName).ToList();

            // In the kernel alone: a second copy in the PostgreSQL package would report every
            // refusal twice in a consumer who has both.
            CollectionAssert.AreEqual(
                id == Kernel ? new[] { analyzer } : Array.Empty<string>(),
                analyzers,
                $"{id}: analyzers/ holds {string.Join(", ", analyzers)}.");

            // The analyzer is no package and no dependency of one.
            Assert.IsFalse(
                Dependencies(Nuspec(id)).Any(d => d.Id.Contains("Analyzers", StringComparison.Ordinal)),
                $"{id}'s nuspec depends on the analyzer's project, which is packed into the kernel and published as nothing.");
        }

        // That it reaches a consumer who references the PostgreSQL package alone is the consumer
        // smoke test's row "a lambda the translator refuses": NuGet hands a consumer the analyzers
        // of a transitive package although the nuspec's dependency says exclude="Build,Analyzers"
        // (measured on SDK 11.0.100), so nothing in the nuspec says whether it does.
    }

    // The analyzer's Roslyn floor (CLAUDE.md, the analyzer): the oldest compiler that runs it, SDK
    // 9.0.300 and Visual Studio 17.14. Stated here and not read from the project file, which is
    // what a bump changes (#481).
    private const string RoslynFloor = "4.14.0.0";

    [TestMethod(DisplayName = "The packed analyzer references Roslyn at its floor, 4.14.0")]
    public void The_packed_analyzer_references_Roslyn_at_its_floor()
    {
        const string analyzer = "analyzers/dotnet/cs/CodoMetis.EFCore.SchemaKit.Analyzers.dll";

        using var package = ZipFile.OpenRead(PackagePath(Kernel, ".nupkg"));
        var entry = package.GetEntry(analyzer);
        Assert.IsNotNull(entry, $"{Kernel}'s package holds no {analyzer}.");

        // What a consumer's compiler loads is the assembly's references, whatever the project
        // file said: a compiler older than one of them does not run the analyzer at all (CS8032).
        using var memory = new MemoryStream();
        using (var stream = entry.Open())
            stream.CopyTo(memory);
        memory.Position = 0;
        using var pe = new System.Reflection.PortableExecutable.PEReader(memory);
        var metadata = pe.GetMetadataReader();
        var roslyn = metadata.AssemblyReferences
            .Select(metadata.GetAssemblyReference)
            .Select(reference => (Name: metadata.GetString(reference.Name), reference.Version))
            .Where(reference => reference.Name.StartsWith("Microsoft.CodeAnalysis", StringComparison.Ordinal))
            .ToList();

        // The reading is of something: the analyzer is built on the compiler's two assemblies.
        CollectionAssert.AreEquivalent(
            new[] { "Microsoft.CodeAnalysis", "Microsoft.CodeAnalysis.CSharp" },
            roslyn.Select(reference => reference.Name).ToList(),
            "The analyzer's references to Roslyn: " + string.Join(", ", roslyn));

        foreach (var (name, version) in roslyn)
            Assert.AreEqual(
                RoslynFloor,
                version.ToString(),
                $"The packed analyzer references {name} {version}. Its floor is {RoslynFloor}: a consumer on an older "
                + "SDK or Visual Studio would lose every SK2xxx diagnostic. A Dependabot entry that raised it is "
                + "DependabotConventionTests' to refuse.");
    }

    [TestMethod(DisplayName = "Each package carries the README its nuspec names")]
    public void Each_package_carries_its_readme()
    {
        foreach (var id in PackageIds)
        {
            var readme = Metadata(Nuspec(id), "readme")?.Value;
            Assert.IsFalse(string.IsNullOrWhiteSpace(readme), $"{id}'s nuspec names no readme (PackageReadmeFile), so nuget.org shows none.");

            using var package = ZipFile.OpenRead(PackagePath(id, ".nupkg"));
            var entry = package.GetEntry(readme!);
            Assert.IsNotNull(entry, $"{id}'s nuspec names the readme '{readme}', and the package holds no such file.");

            using var reader = new StreamReader(entry.Open());
            var text = reader.ReadToEnd();
            StringAssert.StartsWith(text.TrimStart(), $"# {id}", $"{id}'s README is not its own: it does not open with the package's name.");
        }
    }

    [TestMethod(DisplayName = "Each nuspec states the license, the repository and the commit it was built from")]
    public void Each_nuspec_states_license_repository_and_commit()
    {
        var head = Run("git", "rev-parse HEAD").Trim();

        foreach (var id in PackageIds)
        {
            var nuspec = Nuspec(id);

            var license = Metadata(nuspec, "license");
            Assert.AreEqual("expression", license?.Attribute("type")?.Value, $"{id}: the license is not an SPDX expression.");
            Assert.AreEqual(License, license!.Value, $"{id}: the license.");

            var repository = Metadata(nuspec, "repository");
            Assert.IsNotNull(repository, $"{id}: the nuspec has no repository element (RepositoryUrl).");
            Assert.AreEqual("git", repository.Attribute("type")?.Value, $"{id}: the repository's type.");
            Assert.AreEqual(Repository, repository.Attribute("url")?.Value, $"{id}: the repository's URL.");
            Assert.AreEqual(
                head,
                repository.Attribute("commit")?.Value,
                $"{id}: the nuspec's commit is not the commit that was packed. Source Link fetches the sources of that commit.");
        }
    }

    [TestMethod(DisplayName = "Each package targets net11.0 and nothing else")]
    public void Each_package_targets_one_framework()
    {
        foreach (var id in PackageIds)
        {
            var groups = Nuspec(id).Descendants().Where(e => e.Name.LocalName == "group")
                .Select(g => g.Attribute("targetFramework")?.Value).ToList();
            CollectionAssert.AreEqual(new[] { Framework }, groups, $"{id}: the dependency groups are {string.Join(", ", groups)}.");

            using var package = ZipFile.OpenRead(PackagePath(id, ".nupkg"));
            var folders = package.Entries.Where(e => e.FullName.StartsWith("lib/", StringComparison.Ordinal))
                .Select(e => e.FullName.Split('/')[1]).Distinct().ToList();
            CollectionAssert.AreEqual(new[] { Framework }, folders, $"{id}: lib/ holds {string.Join(", ", folders)}.");

            Assert.IsNotNull(package.GetEntry($"lib/{Framework}/{id}.dll"), $"{id}: no assembly in lib/{Framework}/.");
            Assert.IsNotNull(package.GetEntry($"lib/{Framework}/{id}.xml"), $"{id}: no XML documentation in lib/{Framework}/.");
        }
    }

    [TestMethod(DisplayName = "Each package has a symbols package whose PDB links the sources of the packed commit")]
    public void Each_package_has_symbols_with_source_link()
    {
        var head = Run("git", "rev-parse HEAD").Trim();
        var onCi = string.Equals(Environment.GetEnvironmentVariable("CI"), "true", StringComparison.OrdinalIgnoreCase);

        foreach (var id in PackageIds)
        {
            var path = PackagePath(id, ".snupkg");
            Assert.IsTrue(File.Exists(path), $"No {Path.GetFileName(path)} beside the package (IncludeSymbols, SymbolPackageFormat): a debugger gets no symbols for {id}.");

            using var symbols = ZipFile.OpenRead(path);
            var entry = symbols.GetEntry($"lib/{Framework}/{id}.pdb");
            Assert.IsNotNull(entry, $"{Path.GetFileName(path)} holds no lib/{Framework}/{id}.pdb.");

            using var buffer = new MemoryStream();
            using (var stream = entry.Open())
                stream.CopyTo(buffer);
            buffer.Position = 0;

            using var provider = MetadataReaderProvider.FromPortablePdbStream(buffer);
            var pdb = provider.GetMetadataReader();

            var sourceLink = pdb.CustomDebugInformation
                .Select(pdb.GetCustomDebugInformation)
                .Where(information => pdb.GetGuid(information.Kind) == SourceLinkKind)
                .Select(information => Encoding.UTF8.GetString(pdb.GetBlobBytes(information.Value)))
                .SingleOrDefault();

            Assert.IsNotNull(sourceLink, $"{id}: the PDB has no Source Link, so a debugger cannot fetch the sources.");
            StringAssert.Contains(sourceLink, $"/{head}/", $"{id}: Source Link does not point at the packed commit.");

            // CI's build writes every source path under a mapped root, /_/ for the checkout and
            // /_1/ for what is generated outside it: the runner's folders are no part of what was
            // built. On a laptop the paths stay, on purpose (Directory.Build.props).
            if (!onCi) continue;

            var local = pdb.Documents.Select(pdb.GetDocument).Select(document => pdb.GetString(document.Name))
                .Where(name => !Regex.IsMatch(name, @"^/_\d*/"))
                .ToList();
            Assert.AreEqual(0, local.Count, $"{id}: CI is set and these sources keep the build machine's path (ContinuousIntegrationBuild): {string.Join(", ", local.Take(5))}");
        }
    }

    private static string PackagePath(string id, string extension)
        => Path.Combine(Output.Value.Folder, $"{id}.{Output.Value.Version}{extension}");

    private static XDocument Nuspec(string id)
    {
        var path = PackagePath(id, ".nupkg");
        Assert.IsTrue(File.Exists(path), $"No {Path.GetFileName(path)} in {Output.Value.Folder}.");

        using var package = ZipFile.OpenRead(path);
        var entry = package.GetEntry($"{id}.nuspec");
        Assert.IsNotNull(entry, $"{Path.GetFileName(path)} holds no {id}.nuspec.");

        using var stream = entry.Open();
        return XDocument.Load(stream);
    }

    private static XElement? Metadata(XDocument nuspec, string name)
        => nuspec.Root!.Elements().Single(e => e.Name.LocalName == "metadata").Elements().SingleOrDefault(e => e.Name.LocalName == name);

    private static IEnumerable<(string Id, string Version)> Dependencies(XDocument nuspec)
        => nuspec.Descendants().Where(e => e.Name.LocalName == "dependency")
            .Select(e => (e.Attribute("id")!.Value, e.Attribute("version")!.Value));

    private static PackOutput Pack()
    {
        var declared = Declared("Version");

        if (Environment.GetEnvironmentVariable("SCHEMAKIT_PACKAGES") is { Length: > 0 } given)
        {
            var folder = Path.GetFullPath(given, RepositoryLayout.Root);
            Assert.IsTrue(Directory.Exists(folder), $"SCHEMAKIT_PACKAGES names {folder}, which is no folder.");
            return new PackOutput(folder, declared);
        }

        // A version of its own, so that what is packed here can never be taken for a release.
        var version = declared + (declared.Contains('-') ? ".packcheck" : "-packcheck");

        temporary = Path.Combine(Path.GetTempPath(), "schemakit-pack-" + Guid.NewGuid().ToString("N"));
        var packages = Path.Combine(temporary, "packages");

        foreach (var id in PackageIds)
            Run(
                Dotnet,
                $"pack \"{Path.Combine(RepositoryLayout.Source, id, id + ".csproj")}\" -c Release --disable-build-servers "
                + $"--artifacts-path \"{Path.Combine(temporary, "artifacts")}\" -o \"{packages}\" -p:Version={version}");

        return new PackOutput(packages, version);
    }

    /// <summary>The host that runs this test, so that the pack uses the SDK the tests were built with.</summary>
    private static string Dotnet
        => Environment.GetEnvironmentVariable("DOTNET_HOST_PATH") is { Length: > 0 } host
            ? host
            : Path.GetFileNameWithoutExtension(Environment.ProcessPath) == "dotnet"
                ? Environment.ProcessPath!
                : "dotnet";

    private static string Run(string file, string arguments)
    {
        var start = new ProcessStartInfo(file, arguments)
        {
            WorkingDirectory = RepositoryLayout.Root,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
        };

        using var process = Process.Start(start) ?? throw new InvalidOperationException($"Could not start {file}.");
        var error = process.StandardError.ReadToEndAsync();
        var output = process.StandardOutput.ReadToEnd();

        if (!process.WaitForExit(TimeSpan.FromMinutes(10)))
        {
            process.Kill(entireProcessTree: true);
            Assert.Fail($"`{file} {arguments}` did not end within ten minutes.");
        }

        Assert.AreEqual(0, process.ExitCode, $"`{file} {arguments}` failed:{Environment.NewLine}{output}{Environment.NewLine}{error.Result}");
        return output;
    }
}
