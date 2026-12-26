using System.Collections.Concurrent;
using System.Text.RegularExpressions;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Metadata;
using Microsoft.EntityFrameworkCore.Migrations;

namespace CodoMetis.EFCore.SchemaKit.Tests.Harness;

/// <summary>
/// The refusal of #479 as a consumer reads it, and the model with the lines in it that the refusal
/// prints. A test of what a snapshot of 5.x is read as leaves the object out of the model and
/// confirms the drop, as a project does.
/// </summary>
internal static partial class ConfirmedDrops
{
    /// <summary>The objects the message names, each with its table.</summary>
    public static IReadOnlyList<(string Name, string Table)> Objects(string message)
        => [.. ObjectInTheMessage().Matches(message).Select(match => (match.Groups["name"].Value, match.Groups["table"].Value))];

    /// <summary>The lines the message prints: what is behind <c>modelBuilder.</c>, and the names.</summary>
    public static IReadOnlyList<(string Entity, string[] Names)> Lines(string message)
        =>
        [
            .. LineInTheMessage().Matches(message).Select(match => (
                match.Groups["entity"].Value,
                LiteralInALine().Matches(match.Groups["names"].Value).Select(name => Regex.Unescape(name.Groups[1].Value)).ToArray())),
        ];

    public static bool Is(Exception refusal) => refusal is InvalidOperationException and not SchemaValidationException && Lines(refusal.Message).Count > 0;

    /// <summary>
    /// A model with lines of the message in it, pasted at its end as the message says: compiled, with
    /// the one <c>using</c> the message names and none for the entity type's namespace (#680).
    /// </summary>
    public static Action<ModelBuilder> With(Action<ModelBuilder> build, IEnumerable<(string Entity, string[] Names)> lines)
    {
        var pasted = Pasted([.. lines.Select(line => $"modelBuilder.{line.Entity}.AcknowledgeLegacyDrop({string.Join(", ", line.Names.Select(name => SymbolDisplay.FormatLiteral(name, quote: true)))});")]);
        return modelBuilder =>
        {
            build(modelBuilder);
            pasted(modelBuilder);
        };
    }

    // A grid pastes the same few lines again and again.
    private static readonly ConcurrentDictionary<string, Action<ModelBuilder>> Compiled = new();

    /// <summary>Lines as a consumer has them behind the paste. One that does not compile fails the test with the compiler's words.</summary>
    public static Action<ModelBuilder> Pasted(params string[] lines) => Compiled.GetOrAdd(string.Join("\n        ", lines), static body =>
    {
        var code = $$"""
            using CodoMetis.EFCore.SchemaKit;

            public static class Paste
            {
                public static void OnModelCreating(Microsoft.EntityFrameworkCore.ModelBuilder modelBuilder)
                {
                    {{body}}
                }
            }
            """;
        var assembly = Snapshots.Compiled(code, out var errors);
        Assert.IsNotNull(assembly, $"The printed line does not compile:\n{errors}\n{code}");
        return assembly.GetType("Paste")!.GetMethod("OnModelCreating")!.CreateDelegate<Action<ModelBuilder>>();
    });

    /// <summary>
    /// The context of a model against a snapshot, with the drops confirmed the refusal asks for. A
    /// model it does not refuse, or that something else refuses, is handed out as it is.
    /// </summary>
    public static ModelOf Context(Action<DbContextOptionsBuilder<ModelOf>> provider, Action<ModelBuilder> build, Func<DbContext, IRelationalModel> snapshot)
    {
        var context = Leaving.Context(provider, build);
        try
        {
            context.GetServiceOf<IMigrationsModelDiffer>().GetDifferences(snapshot(context), Leaving.Own(context));
            return context;
        }
        catch (InvalidOperationException refused) when (Is(refused))
        {
            context.Dispose();
            return Leaving.Context(provider, With(build, Lines(refused.Message)));
        }
        catch (Exception)
        {
            return context;
        }
    }

    [GeneratedRegex("'(?<name>[^']+)' on the table '(?<table>[^']+)' \\(")]
    private static partial Regex ObjectInTheMessage();

    [GeneratedRegex("""modelBuilder\.(?<entity>Entity(?:<[^()]+>\(\)|\("[^"]+"\)))\.AcknowledgeLegacyDrop\((?<names>(?:"(?:[^"\\]|\\.)*"(?:, )?)+)\);""")]
    private static partial Regex LineInTheMessage();

    [GeneratedRegex("""
        "((?:[^"\\]|\\.)*)"
        """)]
    private static partial Regex LiteralInALine();
}
