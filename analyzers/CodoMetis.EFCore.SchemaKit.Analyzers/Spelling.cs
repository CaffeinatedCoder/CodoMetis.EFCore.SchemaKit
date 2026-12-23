using System;
using System.Collections.Generic;
using System.Linq;
using Microsoft.CodeAnalysis;

namespace CodoMetis.EFCore.SchemaKit.Analyzers;

/// <summary>
/// A spelling's tables, by documentation-comment id: the methods and members it translates and the
/// types it writes a literal of, and those of which only a finite number has one. The text is <c>Tables/Spelling.{Provider}.txt</c>, the provider's
/// name without its blanks, which the kernel's tests write from the spelling itself, so the two
/// cannot hold different entries.
/// </summary>
internal sealed class Spelling
{
    private static readonly Dictionary<string, Spelling?> Known = new(StringComparer.Ordinal);

    private Spelling(string provider, IReadOnlyCollection<string> ids)
    {
        Provider = provider;
        Ids = ids;
        Methods = new HashSet<string>(ids.Where(id => id.StartsWith("M:", StringComparison.Ordinal)), StringComparer.Ordinal);
        Members = new HashSet<string>(ids.Where(id => id.StartsWith("P:", StringComparison.Ordinal)), StringComparer.Ordinal);
        LiteralTypes = new HashSet<string>(ids.Where(id => id.StartsWith("T:", StringComparison.Ordinal)), StringComparer.Ordinal);
        FiniteTypes = new HashSet<string>(ids.Where(id => id.StartsWith("F:", StringComparison.Ordinal)), StringComparer.Ordinal);
    }

    public string Provider { get; }

    /// <summary>Every line of the table, in the order the file holds them.</summary>
    public IReadOnlyCollection<string> Ids { get; }

    public HashSet<string> Methods { get; }

    public HashSet<string> Members { get; }

    public HashSet<string> LiteralTypes { get; }

    /// <summary>The floating-point types of which only a finite number has a literal.</summary>
    public HashSet<string> FiniteTypes { get; }

    /// <summary>The members of <c>Nullable&lt;T&gt;</c> the kernel takes, by name.</summary>
    public static IReadOnlyCollection<string> NullableMembers { get; } = TypeRules.Read("NullableMembers.txt").ToList();

    /// <summary>The spelling a marker names, or null for one the analyzer has no table of.</summary>
    public static Spelling? Of(string? provider)
    {
        if (provider is null)
            return null;

        lock (Known)
        {
            if (!Known.TryGetValue(provider, out var spelling))
            {
                // A provider's name is for a message, "SQL Server", and a file's has no blank and
                // its own case, Spelling.SqlServer.txt: the two are matched without either.
                var wanted = $"Spelling.{provider.Replace(" ", "")}.txt";
                var table = typeof(Spelling).Assembly.GetManifestResourceNames()
                    .FirstOrDefault(name => string.Equals(name, wanted, StringComparison.OrdinalIgnoreCase));
                spelling = table is not null ? new Spelling(provider, TypeRules.Read(table).ToList()) : null;
                Known[provider] = spelling;
            }

            return spelling;
        }
    }

    /// <summary>What the translator names as translated, for a message.</summary>
    public string Translated
        => string.Join(", ", Methods.Concat(Members).Select(id => id.Substring(2).Replace("System.String.", "string.")).OrderBy(id => id, StringComparer.Ordinal));

    public static string Id(ISymbol symbol) => symbol.OriginalDefinition.GetDocumentationCommentId() ?? symbol.Name;
}
