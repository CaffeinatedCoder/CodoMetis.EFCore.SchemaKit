using System.Linq.Expressions;
using System.Text.Encodings.Web;
using System.Text.Json;
using EFCore.ComplexIndexes;
using EFCore.ComplexIndexes.PostgreSQL;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Metadata;

namespace Legacy5x.CopyNames;

// The names 5.6.0 gave the copies of an index and of a constraint in the tables of a TPC hierarchy
// (CodoMetis.EFCore.SchemaKit#545), for a hundred hierarchies made of a number each: what it stored,
// and what its own generator called each object.

public sealed class CopyNamesContext(Hierarchies model) : DbContext
{
    protected override void OnConfiguring(DbContextOptionsBuilder options) => options
        .UseNpgsql("Host=localhost;Database=legacy5x")
        .UseNpgsqlComplexIndexes()
        .EnableServiceProviderCaching(false)
        .ConfigureWarnings(w => w.Default(WarningBehavior.Ignore));

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        model.Tables(modelBuilder);
        foreach (var declared in model.Declarations)
        {
            switch (declared.On)
            {
                case nameof(Box): Declare<Box>(modelBuilder, declared, x => x.DepotId, x => x.During, x => new { x.DepotId, x.Label }, x => new { x.DepotId, x.Id }, x => new { x.Label, x.DepotId }); break;
                case nameof(Carton): Declare<Carton>(modelBuilder, declared, x => x.DepotId, x => x.During, x => new { x.DepotId, x.Label }, x => new { x.DepotId, x.Id }, x => new { x.Label, x.DepotId }); break;
                default: Declare<Bin>(modelBuilder, declared, x => x.DepotId, x => x.During, x => new { x.DepotId, x.Label }, x => new { x.DepotId, x.Id }, x => new { x.Label, x.DepotId }); break;
            }
        }
    }

    private static void Declare<T>(
        ModelBuilder modelBuilder, Declared declared, Expression<Func<T, object?>> depot, Expression<Func<T, object?>> during, params Expression<Func<T, object>>[] keys)
        where T : class
    {
        var condition = Hierarchies.Condition(declared);
        if (!declared.IsConstraint)
        {
            modelBuilder.Entity<T>().HasComplexCompositeIndex(keys[declared.Keys], filter: condition, indexName: declared.Name);
            return;
        }

        modelBuilder.Entity<T>().HasExclusionConstraint(c =>
        {
            var constraint = c.WithEquality(depot).WithOverlaps(during).HasFilter(condition);
            if (declared.Name is not null) constraint.HasName(declared.Name.Replace("ix_", "ex_"));
        });
    }
}

public static class CopyNamesOf5x
{
    private static readonly JsonSerializerOptions Readable = new() { Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping };

    /// <summary>One line for each hierarchy in which 5.6.0 shortened a name: its number, what 5.6.0 stored, and what its script creates.</summary>
    public static void Write(string path)
    {
        List<string> lines = [];
        for (var number = 0; lines.Count < 100; number++)
        {
            Hierarchies model = new(number);
            using CopyNamesContext context = new(model);
            string script;
            try
            {
                script = context.Database.GenerateCreateScript();
            }
            catch (Exception refused) when (refused is InvalidOperationException or ArgumentException)
            {
                // Two names 5.6.0 refused, so no database has them.
                continue;
            }

            var created = Hierarchies.Created(script.Split(';'));
            if (!created.Any(name => name.Contains('~'))) continue;

            lines.Add(JsonSerializer.Serialize(new { number, stored = Stored(context), created }, Readable));
        }

        File.WriteAllText(path, string.Join('\n', lines) + '\n');
    }

    /// <summary>The same for the hierarchies in which only an order tells the copies apart, each by its name.</summary>
    public static void WriteOrdered(string path)
    {
        List<string> lines = [];
        foreach (var (name, model) in Hierarchies.ToldApartByOrder)
        {
            using CopyNamesContext context = new(model);
            lines.Add(JsonSerializer.Serialize(new { name, stored = Stored(context), created = Hierarchies.Created(context.Database.GenerateCreateScript().Split(';')) }, Readable));
        }

        File.WriteAllText(path, string.Join('\n', lines) + '\n');
    }

    private static IEnumerable<string[]> Stored(DbContext context) => context.GetService<IDesignTimeModel>().Model.GetEntityTypes()
        .SelectMany(type => type.GetAnnotations().Where(annotation => annotation.Name.StartsWith("Custom", StringComparison.Ordinal))
            .Select(annotation => new[] { type.ClrType.Name, annotation.Name, (string)annotation.Value! }));
}
