using System.Reflection;
using System.Text.RegularExpressions;
using CodoMetis.EFCore.SchemaKit.SqlServer;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Design.Internal;
using Microsoft.EntityFrameworkCore.Migrations.Design;
using Microsoft.Extensions.DependencyInjection;
using Previews.SqlServer;

// <version> <file>: the snapshot EF Core's own scaffolder writes with that version's package.
var (version, file) = (args[0], args[1]);

if (Array.IndexOf(PreviewModel.Versions, version) < 0)
    return Fail($"{version} is not among PreviewModel.Versions.");

var package = typeof(SqlServerIndex).Assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()!.InformationalVersion.Split('+')[0];
if (package != version)
    return Fail($"The package that was restored is {package}, not {version}.");

var options = new DbContextOptionsBuilder<PreviewContext>().UseSqlServer("Server=localhost;Database=none", o => o.UseSchemaKit()).Options;
using var context = new PreviewContext(options, version);
var here = Assembly.GetExecutingAssembly();
var snapshot = new DesignTimeServicesBuilder(here, here, new OperationReporter(handler: null), [])
    .Build(context)
    .GetRequiredService<IMigrationsScaffolder>()
    .ScaffoldMigration("Initial", rootNamespace: "Previews.SqlServer")
    .SnapshotCode;

var written = Regex.Matches(snapshot, """HasAnnotation\("CodoMetis:([^:"]+):[0-9a-f]+", "\{\\"\$kind\\":\\"([^\\]+)\\""")
    .GroupBy(match => $"{match.Groups[1].Value} {match.Groups[2].Value}")
    .ToDictionary(kind => kind.Key, kind => kind.Count());
var missing = PreviewModel.Declared(version).Where(kind => written.GetValueOrDefault(kind.Key) != kind.Value)
    .Select(kind => $"{kind.Key}: {written.GetValueOrDefault(kind.Key)} of {kind.Value}").ToList();
if (missing.Count > 0 || written.Count != PreviewModel.Declared(version).Count)
    return Fail($"{version} wrote other declarations than the model has: {string.Join(", ", missing)}. It wrote {string.Join(", ", written.Select(kind => $"{kind.Key} {kind.Value}"))}.");

// The one thing that differs between two runs: the migration's id carries the time.
File.WriteAllText(file, Regex.Replace(snapshot, "\"[0-9]{14}_Initial\"", "\"20260101000000_Initial\""));
return 0;

static int Fail(string why)
{
    Console.Error.WriteLine(why);
    return 1;
}
