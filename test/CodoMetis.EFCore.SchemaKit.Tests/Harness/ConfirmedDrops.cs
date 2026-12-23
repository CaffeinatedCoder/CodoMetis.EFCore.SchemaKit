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

    /// <summary>The lines the message prints: what is behind <c>modelBuilder.</c>, and the names.</summary>
    public static IReadOnlyList<(string Entity, string[] Names)> Lines(string message)
        =>
        [
            .. LineInTheMessage().Matches(message).Select(match => (
                match.Groups["entity"].Value,
                LiteralInALine().Matches(match.Groups["names"].Value).Select(name => Regex.Unescape(name.Groups[1].Value)).ToArray())),
        ];

    public static bool Is(Exception refusal) => refusal is InvalidOperationException and not SchemaValidationException && Lines(refusal.Message).Count > 0;

    /// <summary>A model with lines of the message in it: the entity type each names, by the name the line has for it.</summary>
    public static Action<ModelBuilder> With(Action<ModelBuilder> build, IEnumerable<(string Entity, string[] Names)> lines) => modelBuilder =>
    {
        build(modelBuilder);
        foreach (var (entity, names) in lines)
        {
            var type = modelBuilder.Model.GetEntityTypes().Single(type => entity == $"Entity<{type.ClrType.ShortDisplayName()}>()" || entity == $"Entity(\"{type.Name}\")");
            modelBuilder.Entity(type.Name).AcknowledgeLegacyDrop(names);
        }
    };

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
