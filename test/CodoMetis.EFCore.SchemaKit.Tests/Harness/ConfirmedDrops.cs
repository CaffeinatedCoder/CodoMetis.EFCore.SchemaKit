using System.Collections.Concurrent;
using System.Text.RegularExpressions;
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

    /// <summary>
    /// A line the message prints, with the names in it as the literals they are printed as: what is
    /// pasted is <see cref="Text" />, and nothing here writes a line or a literal of its own.
    /// </summary>
    public sealed record Line(string Text)
    {
        private Match Parts => PartsOfALine().Match(Text);

        /// <summary>What is behind <c>modelBuilder.</c>.</summary>
        public string Entity => Parts.Groups["entity"].Value;

        private IEnumerable<string> Literals => LiteralInALine().Matches(Parts.Groups["names"].Value).Select(literal => literal.Value);

        public string[] Names => [.. Literals.Select(Name)];

        /// <summary>The line with one of its names taken out by hand; none where it was the only one.</summary>
        public Line? Without(string name)
        {
            var left = Literals.Where(literal => Name(literal) != name).ToList();
            var names = Parts.Groups["names"];
            return left.Count == 0 ? null : new Line(Text[..names.Index] + string.Join(", ", left) + Text[(names.Index + names.Length)..]);
        }

        private static string Name(string literal) => Regex.Unescape(literal[1..^1]);
    }

    /// <summary>The lines the message prints, each as it stands there.</summary>
    public static IReadOnlyList<Line> Lines(string message)
        => [.. message.Split('\n').Select(line => line.Trim(' ')).Where(line => line.StartsWith("modelBuilder.", StringComparison.Ordinal)).Select(line => new Line(line))];

    public static bool Is(Exception refusal) => refusal is InvalidOperationException and not SchemaValidationException && Lines(refusal.Message).Count > 0;

    /// <summary>
    /// A model with lines of the message in it, pasted at its end as the message says: compiled as they
    /// were printed, with the one <c>using</c> the message names and none for the entity type's
    /// namespace (#680). The place is the namespace of the file they are pasted into.
    /// </summary>
    public static Action<ModelBuilder> With(Action<ModelBuilder> build, IEnumerable<Line> lines, string? place = null)
    {
        var pasted = Pasted(place, string.Join("\n        ", lines.Select(line => line.Text)));
        return modelBuilder =>
        {
            build(modelBuilder);
            pasted(modelBuilder);
        };
    }

    // A grid pastes the same few lines again and again.
    private static readonly ConcurrentDictionary<(string? Place, string Lines), Action<ModelBuilder>> Compiled = new();

    /// <summary>Lines as a consumer has them behind the paste, in a namespace or in none. What does not compile fails the test with the compiler's words.</summary>
    private static Action<ModelBuilder> Pasted(string? place, string lines) => Compiled.GetOrAdd((place, lines), static paste =>
    {
        var code = $$"""
            using CodoMetis.EFCore.SchemaKit;
            {{(paste.Place is null ? "" : $"namespace {paste.Place};")}}
            public static class Paste
            {
                public static void OnModelCreating(global::Microsoft.EntityFrameworkCore.ModelBuilder modelBuilder)
                {
                    {{paste.Lines}}
                }
            }
            """;
        var assembly = Snapshots.Compiled(code, out var errors);
        Assert.IsNotNull(assembly, $"The printed line does not compile:\n{errors}\n{code}");
        return assembly.GetTypes().Single(type => type.Name == "Paste").GetMethod("OnModelCreating")!.CreateDelegate<Action<ModelBuilder>>();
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

    [GeneratedRegex("""^modelBuilder\.(?<entity>Entity(?:<.+>\(\)|\("(?:[^"\\]|\\.)*"\)))\.AcknowledgeLegacyDrop\((?<names>.*)\);$""")]
    private static partial Regex PartsOfALine();

    [GeneratedRegex("""
        "(?:[^"\\]|\\.)*"
        """)]
    private static partial Regex LiteralInALine();
}
