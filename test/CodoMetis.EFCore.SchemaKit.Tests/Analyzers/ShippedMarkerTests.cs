using System.Linq.Expressions;
using System.Reflection;
using CodoMetis.EFCore.SchemaKit.Analyzers;
using CodoMetis.EFCore.SchemaKit.PostgreSQL;
using CodoMetis.EFCore.SchemaKit.SqlServer;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.Diagnostics;

namespace CodoMetis.EFCore.SchemaKit.Tests.Analyzers;

/// <summary>
/// The analyzer (#31) meets a consumer's lambdas through the marker a provider's package puts on
/// its parameters, an internal attribute it reads from the compiled assembly by its name: the
/// PostgreSQL package's, and the SQL Server package's (#379). A parameter without
/// the marker is a lambda the analyzer never sees, and nothing else would say so.
/// </summary>
[TestClass]
public sealed class ShippedMarkerTests
{
    private const string MarkerName = "DeclarationLambdaAttribute";

    [TestMethod(DisplayName = "Every lambda a consumer hands the PostgreSQL package is marked for the analyzer")]
    public void Every_lambda_parameter_of_the_PostgreSQL_package_is_marked()
    {
        var parameters = typeof(PgSchema).Assembly.GetExportedTypes()
            .SelectMany(type => type.GetMethods(BindingFlags.Public | BindingFlags.Instance | BindingFlags.Static | BindingFlags.DeclaredOnly))
            .SelectMany(method => method.GetParameters().Select(parameter => (Method: method, Parameter: parameter)))
            .Where(p => IsLambda(p.Parameter.ParameterType))
            .ToList();

        // The premise: the factory's methods are found.
        Assert.IsGreaterThan(40, parameters.Count, $"Only {parameters.Count} lambda parameters were found.");

        var unmarked = parameters
            .Where(p => Marker(p.Parameter) is not { } marker || !Equals(marker.ConstructorArguments.Single().Value, PgSchema.Spelling.Provider))
            .Select(p => $"{p.Method.DeclaringType!.Name}.{p.Method.Name}({p.Parameter.Name})")
            .Distinct()
            .ToList();

        Assert.IsEmpty(
            unmarked,
            $"These parameters take a lambda and carry no [{MarkerName}(\"{PgSchema.Spelling.Provider}\")], so the analyzer does not "
            + "look at what a consumer writes there: " + string.Join(", ", unmarked));

        // The marker adds nothing to the packages' public surface. The analyzer takes it by its
        // name, from any namespace (#426), so where it is declared is the package's own affair.
        var marker = Marker(parameters[0].Parameter)!.AttributeType;
        Assert.IsFalse(marker.IsPublic, $"{marker.FullName} is public.");

        // The role (#409): a carried column is a path alone, which the factory refuses more than
        // at the call (Indexes.Paths). A key, an element and a condition of PostgreSQL's take
        // every lambda the translator takes, and state none.
        var wrong = parameters
            .Where(p => Role(p.Parameter) != (p.Parameter.Name == "include" ? "Path" : null))
            .Select(p => $"{p.Method.DeclaringType!.Name}.{p.Method.Name}({p.Parameter.Name}): {Role(p.Parameter) ?? "no role"}")
            .Distinct()
            .ToList();
        Assert.IsTrue(parameters.Any(p => p.Parameter.Name == "include"), "The premise: a carried column is found.");
        Assert.IsEmpty(wrong, "These parameters state another role than the factory enforces: " + string.Join(", ", wrong));
    }

    /// <summary>
    /// A consumer's code against the shipped assemblies, with the analyzer: each way into the
    /// factory reports a conversion the translator refuses, on its own line, and its twin that the
    /// translator takes reports nothing.
    /// </summary>
    [TestMethod(DisplayName = "A refused lambda is reported through each of the PostgreSQL package's entry points")]
    public async Task A_refused_lambda_is_reported_through_each_entry_point()
    {
        string[] refused =
        [
            "pg.BTree([pg.Key(x => (int)x.Amount).Desc()]),",
            "pg.BTree(x => (int)x.Amount),",
            "pg.BTree(x => x.Count, where: x => (int)x.Amount == 2),",
            "pg.BTree(x => x.Count, include: [x => (int)x.Amount]),",
            "pg.Hash(x => (int)x.Amount),",
            "pg.Gin(x => x.Tags, where: x => (int)x.Amount == 2),",
            "pg.Exclusion(pg.Equal(x => (int)x.Amount).Overlaps(x => x.Period)),",
            "pg.Exclusion(pg.Overlaps(x => x.Period).Equal(x => (int)x.Amount)),",
            "pg.Exclusion(pg.WithUncheckedOperator(x => (int)x.Amount, \"<>\")),",
            "pg.Exclusion(pg.Overlaps(x => x.Period), where: x => (int)x.Amount == 2),",
            "pg.BTree(x => x.Count).AndWhere(x => (int)x.Amount == 2),",
            "pg.Exclusion(pg.Overlaps(x => x.Period)).AndWhere(x => (int)x.Amount == 2),",
            "pg.SpGistExclusion(x => x.Period, where: x => (int)x.Amount == 2),",
            "pg.SpGistExclusion(x => x.Period).AndWhere(x => (int)x.Amount == 2),",
            "pg.DeleteGuard(\"rc\", when: x => (int)x.Amount == 2),",
        ];

        // And with the part inside Sql.Unchecked, which every lambda parameter takes (#715) and which hides nothing.
        refused = [.. refused, .. refused.Select(line => System.Text.RegularExpressions.Regex.Replace(line, @"\(int\)x\.Amount( == 2)?", "Sql.Unchecked($0)"))];
        var taken = refused.Select(line => line.Replace("(int)x.Amount", "x.Count", StringComparison.Ordinal)).ToArray();
        string[] standalone =
        [
            "public static readonly PgPredicate<Doc> Refused = PgSchema.Where<Doc>(x => (int)x.Amount == 2);",
            "public static readonly PgPredicate<Doc> Taken = PgSchema.Where<Doc>(x => x.Count == 2);",
        ];

        var lines = new List<string>
        {
            "using System; using System.Collections.Generic; using Microsoft.EntityFrameworkCore; using NpgsqlTypes;",
            "using CodoMetis.EFCore.SchemaKit; using CodoMetis.EFCore.SchemaKit.PostgreSQL;",
            "public sealed class Doc { public int Id { get; set; } public int Count { get; set; } public decimal Amount { get; set; } public int[] Tags { get; set; } = []; public NpgsqlRange<DateOnly> Period { get; set; } }",
            "public static class Model {",
            standalone[0],
            standalone[1],
            "public static void Apply(ModelBuilder modelBuilder) => modelBuilder.Entity<Doc>().DeclarePostgres(pg => [",
        };
        var first = lines.Count;
        lines.AddRange(refused);
        lines.AddRange(taken);
        lines.Add("]); }");

        var compilation = CSharpCompilation.Create(
            "ShippedMarker" + Guid.NewGuid().ToString("N"),
            [CSharpSyntaxTree.ParseText(string.Join("\n", lines))],
            References.Value,
            new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary, nullableContextOptions: NullableContextOptions.Enable));

        var errors = compilation.GetDiagnostics().Where(d => d.Severity == DiagnosticSeverity.Error).ToList();
        Assert.IsEmpty(errors, "The consumer does not compile:\n" + string.Join("\n", errors.Take(10)));

        var reported = (await compilation.WithAnalyzers([new DeclarationLambdaAnalyzer()]).GetAnalyzerDiagnosticsAsync())
            .ToLookup(d => d.Location.GetLineSpan().StartLinePosition.Line, d => d.Id);

        Assert.AreEqual("SK2001", string.Join(",", reported[4]), $"Not reported as SK2001: {standalone[0]}");
        Assert.IsEmpty(reported[5], $"Reported: {standalone[1]}");

        for (var i = 0; i < refused.Length; i++)
            Assert.AreEqual("SK2001", string.Join(",", reported[first + i]), $"Not reported as SK2001 once: {refused[i]}");
        for (var i = 0; i < taken.Length; i++)
            Assert.IsEmpty(reported[first + refused.Length + i], $"Reported: {taken[i]}");
    }

    [TestMethod(DisplayName = "Every lambda a consumer hands the SQL Server package is marked for the analyzer")]
    public void Every_lambda_parameter_of_the_SQL_Server_package_is_marked()
    {
        var provider = SqlServerSchema.Spelling.Provider;
        var parameters = typeof(SqlServerSchema).Assembly.GetExportedTypes()
            .SelectMany(type => type.GetMethods(BindingFlags.Public | BindingFlags.Instance | BindingFlags.Static | BindingFlags.DeclaredOnly))
            .SelectMany(method => method.GetParameters().Select(parameter => (Method: method, Parameter: parameter)))
            .Where(p => IsLambda(p.Parameter.ParameterType))
            .ToList();

        // The premise: the factory's methods are found. A key and a carried column are lambdas
        // too, and marked: what the translator refuses in one is reported like any other.
        Assert.IsGreaterThan(7, parameters.Count, $"Only {parameters.Count} lambda parameters were found.");
        CollectionAssert.IsSubsetOf(new[] { "key", "where", "include", "condition" }, parameters.Select(p => p.Parameter.Name).Distinct().ToList());

        var unmarked = parameters
            .Where(p => Marker(p.Parameter) is not { } marker || !Equals(marker.ConstructorArguments.Single().Value, provider))
            .Select(p => $"{p.Method.DeclaringType!.Name}.{p.Method.Name}({p.Parameter.Name})")
            .Distinct()
            .ToList();

        Assert.IsEmpty(
            unmarked,
            $"These parameters take a lambda and carry no [{MarkerName}(\"{provider}\")], so the analyzer does not "
            + "look at what a consumer writes there: " + string.Join(", ", unmarked));

        var marker = Marker(parameters[0].Parameter)!.AttributeType;
        Assert.IsFalse(marker.IsPublic, $"{marker.FullName} is public.");
        Assert.AreNotSame(marker.Assembly, typeof(PgSchema).Assembly, "Each package defines its own marker.");

        // The role (#409): every lambda of the package takes fewer than the translator takes. A
        // key and a carried column are a property alone (SqlServerPaths), and a condition is a
        // filter's (SqlServerFilters.RequireForm). A parameter added without its role is a
        // refusal at the call that the analyzer does not report.
        var wrong = parameters
            .Where(p => Role(p.Parameter) != (IsCondition(p.Parameter.ParameterType) ? "SqlServerFilter" : "Path"))
            .Select(p => $"{p.Method.DeclaringType!.Name}.{p.Method.Name}({p.Parameter.Name}): {Role(p.Parameter) ?? "no role"}")
            .Distinct()
            .ToList();
        Assert.IsEmpty(wrong, "These parameters state another role than the factory enforces: " + string.Join(", ", wrong));
    }

    /// <summary>
    /// What the SQL Server package refuses at the call beyond the translator, through each entry
    /// point, reported as the role's rule (#409): a key or a carried column that is more than a
    /// property, and each form no filter of SQL Server takes. Each twin is taken and reports
    /// nothing. The PostgreSQL package's carried column is a path alone too, and its key is not:
    /// the rule reads the role, and not where a lambda stands.
    /// </summary>
    [TestMethod(DisplayName = "A lambda a package refuses for its role is reported through each entry point")]
    public async Task A_lambda_a_package_refuses_for_its_role_is_reported_through_each_entry_point()
    {
        (string Refused, string Taken, string Id)[] rows =
        [
            ("ss.Clustered([ss.Key(x => x.Name.ToLower()).Desc()]),", "ss.Clustered([ss.Key(x => x.Name).Desc()]),", "SK2012"),
            ("ss.Clustered(x => x.Name.ToLower()),", "ss.Clustered(x => x.Name),", "SK2012"),
            ("ss.Nonclustered(x => x.Name.ToLower()),", "ss.Nonclustered(x => x.Name),", "SK2012"),
            ("ss.Nonclustered([ss.Key(x => x.Name + \"-\")]),", "ss.Nonclustered([ss.Key(x => x.Name)]),", "SK2012"),
            ("ss.Nonclustered(x => x.Count, include: [x => x.Name.Length]),", "ss.Nonclustered(x => x.Count, include: [x => x.Name]),", "SK2012"),
            ("ss.Nonclustered(x => x.Count, where: x => x.Count > 1 || x.Id == 2),", "ss.Nonclustered(x => x.Count, where: x => x.Count > 1 && x.Id == 2),", "SK2013"),
            ("ss.Nonclustered([ss.Key(x => x.Count)], where: x => x.Name.ToLower() == \"a\"),", "ss.Nonclustered([ss.Key(x => x.Count)], where: x => x.Name == \"a\"),", "SK2014"),
            ("ss.Nonclustered(x => x.Count).AndWhere(x => x.Count > x.Id),", "ss.Nonclustered(x => x.Count).AndWhere(x => x.Count > 2),", "SK2015"),
            ("ss.Nonclustered(x => x.Count).AndWhere(SqlServerSchema.Where<Doc>(x => 5 < x.Count)),", "ss.Nonclustered(x => x.Count).AndWhere(SqlServerSchema.Where<Doc>(x => x.Count > 5)),", "SK2016"),
        ];

        // And with the lambda's body inside Sql.Unchecked, which changes no role (#715).
        static string InMarker(string line) => System.Text.RegularExpressions.Regex.Replace(line, @"(?<=x => )(?!x\.Count, )(?<body>(?:[^,()\]]|\([^()]*\))+)(?=[,)\]])", "Sql.Unchecked(${body})");
        rows = [.. rows, .. rows.Select(row => (InMarker(row.Refused), InMarker(row.Taken), row.Id))];
        StringAssert.Contains(rows[^4].Refused, "where: x => Sql.Unchecked(x.Count > 1 || x.Id == 2)");

        (string Refused, string Taken, string? Id)[] postgres =
        [
            ("pg.BTree(x => x.Count, include: [x => x.Name.ToLower()]),", "pg.BTree(x => x.Count, include: [x => x.Name]),", "SK2012"),
            ("pg.BTree(x => x.Name.ToLower()),", "pg.BTree(x => x.Name),", null),
        ];

        var lines = new List<string>
        {
            "using System; using System.Collections.Generic; using Microsoft.EntityFrameworkCore;",
            "using CodoMetis.EFCore.SchemaKit; using CodoMetis.EFCore.SchemaKit.SqlServer; using CodoMetis.EFCore.SchemaKit.PostgreSQL;",
            "public sealed class Doc { public int Id { get; set; } public int Count { get; set; } public string Name { get; set; } = \"\"; }",
            "public static class Model {",
            "public static void Apply(ModelBuilder modelBuilder) => modelBuilder.Entity<Doc>().DeclareSqlServer(ss => [",
        };
        var first = lines.Count;
        lines.AddRange(rows.Select(row => row.Refused));
        lines.AddRange(rows.Select(row => row.Taken));
        lines.Add("]);");
        lines.Add("public static void ApplyPostgres(ModelBuilder modelBuilder) => modelBuilder.Entity<Doc>().DeclarePostgres(pg => [");
        var firstPostgres = lines.Count;
        lines.AddRange(postgres.Select(row => row.Refused));
        lines.AddRange(postgres.Select(row => row.Taken));
        lines.Add("]); }");

        var compilation = CSharpCompilation.Create(
            "ShippedRoles" + Guid.NewGuid().ToString("N"),
            [CSharpSyntaxTree.ParseText(string.Join("\n", lines))],
            References.Value
                .Append(MetadataReference.CreateFromFile(typeof(SqlServerSchema).Assembly.Location))
                .Append(MetadataReference.CreateFromFile(typeof(Microsoft.EntityFrameworkCore.SqlServerDbContextOptionsExtensions).Assembly.Location)),
            new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary, nullableContextOptions: NullableContextOptions.Enable));

        var errors = compilation.GetDiagnostics().Where(d => d.Severity == DiagnosticSeverity.Error).ToList();
        Assert.IsEmpty(errors, "The consumer does not compile:\n" + string.Join("\n", errors.Take(10)));

        var reported = (await compilation.WithAnalyzers([new DeclarationLambdaAnalyzer()]).GetAnalyzerDiagnosticsAsync())
            .ToLookup(d => d.Location.GetLineSpan().StartLinePosition.Line, d => d.Id);

        for (var i = 0; i < rows.Length; i++)
        {
            Assert.AreEqual(rows[i].Id, string.Join(",", reported[first + i]), $"Not reported as {rows[i].Id} once: {rows[i].Refused}");
            Assert.IsEmpty(reported[first + rows.Length + i], $"Reported: {rows[i].Taken}");
        }

        for (var i = 0; i < postgres.Length; i++)
        {
            Assert.AreEqual(postgres[i].Id ?? "", string.Join(",", reported[firstPostgres + i]), $"Not reported as {postgres[i].Id ?? "nothing"}: {postgres[i].Refused}");
            Assert.IsEmpty(reported[firstPostgres + postgres.Length + i], $"Reported: {postgres[i].Taken}");
        }
    }

    /// <summary>
    /// A consumer's code against the shipped SQL Server package, with the analyzer: each way into
    /// the factory reports what the translator refuses under SQL Server's spelling, and its twin
    /// reports nothing. The last pair is the spelling's own: a <c>ushort</c> that is the fallback
    /// of a <c>??</c> is a value SQL Server's spelling writes no literal of (<c>SK2010</c>), and
    /// an <c>int</c> is one it does. A <c>??</c> compared is something computed, which no filter
    /// of SQL Server takes, so both are refused for the condition's form too (<c>SK2014</c>, #409),
    /// where the package refuses them at the call.
    /// </summary>
    [TestMethod(DisplayName = "A refused lambda is reported through each of the SQL Server package's entry points")]
    public async Task A_refused_lambda_is_reported_through_each_entry_point_of_the_SQL_Server_package()
    {
        string[] refused =
        [
            "ss.Clustered([ss.Key(x => (int)x.Amount).Desc()]),",
            "ss.Clustered(x => (int)x.Amount),",
            "ss.Nonclustered(x => (int)x.Amount),",
            "ss.Nonclustered([ss.Key(x => (int)x.Amount)]),",
            "ss.Nonclustered(x => x.Count, where: x => (int)x.Amount == 2),",
            "ss.Nonclustered([ss.Key(x => x.Count)], where: x => (int)x.Amount == 2),",
            "ss.Nonclustered(x => x.Count, include: [x => (int)x.Amount]),",
            "ss.Nonclustered(x => x.Count).AndWhere(x => (int)x.Amount == 2),",
        ];

        // And with the part inside Sql.Unchecked, which every lambda parameter takes (#715) and which hides nothing.
        refused = [.. refused, .. refused.Select(line => System.Text.RegularExpressions.Regex.Replace(line, @"\(int\)x\.Amount( == 2)?", "Sql.Unchecked($0)"))];
        var taken = refused.Select(line => line.Replace("(int)x.Amount", "x.Count", StringComparison.Ordinal)).ToArray();
        string[] standalone =
        [
            "public static readonly SqlServerPredicate<Doc> Refused = SqlServerSchema.Where<Doc>(x => (int)x.Amount == 2);",
            "public static readonly SqlServerPredicate<Doc> Taken = SqlServerSchema.Where<Doc>(x => x.Count == 2);",
            "public static readonly SqlServerPredicate<Doc> NoLiteral = SqlServerSchema.Where<Doc>(x => (x.Level ?? Floor) == x.Level);",
            "public static readonly SqlServerPredicate<Doc> ALiteral = SqlServerSchema.Where<Doc>(x => (x.Rank ?? Count) == x.Rank);",
        ];

        var lines = new List<string>
        {
            "using System; using System.Collections.Generic; using Microsoft.EntityFrameworkCore;",
            "using CodoMetis.EFCore.SchemaKit; using CodoMetis.EFCore.SchemaKit.SqlServer;",
            "public sealed class Doc { public int Id { get; set; } public int Count { get; set; } public decimal Amount { get; set; } public ushort? Level { get; set; } public int? Rank { get; set; } }",
            "public static class Model {",
            "private static readonly ushort Floor = 5; private static readonly int Count = 5;",
            standalone[0],
            standalone[1],
            standalone[2],
            standalone[3],
            "public static void Apply(ModelBuilder modelBuilder) => modelBuilder.Entity<Doc>().DeclareSqlServer(ss => [",
        };
        var first = lines.Count;
        lines.AddRange(refused);
        lines.AddRange(taken);
        lines.Add("]); }");

        var compilation = CSharpCompilation.Create(
            "ShippedMarker" + Guid.NewGuid().ToString("N"),
            [CSharpSyntaxTree.ParseText(string.Join("\n", lines))],
            References.Value
                .Append(MetadataReference.CreateFromFile(typeof(SqlServerSchema).Assembly.Location))
                .Append(MetadataReference.CreateFromFile(typeof(Microsoft.EntityFrameworkCore.SqlServerDbContextOptionsExtensions).Assembly.Location)),
            new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary, nullableContextOptions: NullableContextOptions.Enable));

        var errors = compilation.GetDiagnostics().Where(d => d.Severity == DiagnosticSeverity.Error).ToList();
        Assert.IsEmpty(errors, "The consumer does not compile:\n" + string.Join("\n", errors.Take(10)));

        var reported = (await compilation.WithAnalyzers([new DeclarationLambdaAnalyzer()]).GetAnalyzerDiagnosticsAsync())
            .ToLookup(d => d.Location.GetLineSpan().StartLinePosition.Line, d => d.Id);

        Assert.AreEqual("SK2001", string.Join(",", reported[5]), $"Not reported as SK2001: {standalone[0]}");
        Assert.IsEmpty(reported[6], $"Reported: {standalone[1]}");
        Assert.AreEqual("SK2010,SK2014", string.Join(",", reported[7].Order(StringComparer.Ordinal)), $"Not reported as SK2010 and SK2014: {standalone[2]}");
        Assert.AreEqual("SK2014", string.Join(",", reported[8]), $"Not reported as SK2014 alone: {standalone[3]}");

        for (var i = 0; i < refused.Length; i++)
            Assert.AreEqual("SK2001", string.Join(",", reported[first + i]), $"Not reported as SK2001 once: {refused[i]}");
        for (var i = 0; i < taken.Length; i++)
            Assert.IsEmpty(reported[first + refused.Length + i], $"Reported: {taken[i]}");
    }

    private static bool IsLambda(Type type)
        => type.IsGenericType
           && (type.GetGenericTypeDefinition() == typeof(Expression<>)
               || (type.GetGenericTypeDefinition() == typeof(IEnumerable<>) && IsLambda(type.GetGenericArguments()[0])));

    private static CustomAttributeData? Marker(ParameterInfo parameter)
        => parameter.CustomAttributes.SingleOrDefault(a => a.AttributeType.Name == MarkerName);

    // The role a marker states, as the analyzer reads it: the named argument Role, a string.
    private static string? Role(ParameterInfo parameter)
        => Marker(parameter)?.NamedArguments.SingleOrDefault(a => a.MemberName == "Role").TypedValue.Value as string;

    private static bool IsCondition(Type type)
        => type.IsGenericType && type.GetGenericTypeDefinition() == typeof(Expression<>)
           && type.GetGenericArguments()[0] is { IsGenericType: true } function && function.GetGenericArguments() is [_, var result] && result == typeof(bool);

    // The shipped assemblies and what they are built on; nothing of this test project.
    private static readonly Lazy<List<MetadataReference>> References = new(
        () => ((string)AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES")!)
             .Split(Path.PathSeparator)
             .Append(typeof(PgSchema).Assembly.Location)
             .Append(typeof(KeyTarget).Assembly.Location)
             .Append(typeof(NpgsqlTypes.NpgsqlRange<>).Assembly.Location)
             .Append(typeof(Microsoft.EntityFrameworkCore.NpgsqlDbContextOptionsBuilderExtensions).Assembly.Location)
             .Append(typeof(Microsoft.EntityFrameworkCore.DbContext).Assembly.Location)
             .Append(typeof(Microsoft.EntityFrameworkCore.RelationalModelBuilderExtensions).Assembly.Location)
             .Distinct()
             .Select(path => (MetadataReference)MetadataReference.CreateFromFile(path))
             .ToList());
}
