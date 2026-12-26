using System.Linq.Expressions;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Metadata;
using Microsoft.EntityFrameworkCore.Migrations;

namespace CodoMetis.EFCore.SchemaKit.PostgreSQL.Tests.Harness;

/// <summary>A paper with three strings in columns of a type of their own, which a test states (issue 673).</summary>
public sealed class Paper
{
    public int Id { get; set; }
    public int Total { get; set; }
    public string Doc { get; set; } = "";
    public string Other { get; set; } = "";
    public string? Maybe { get; set; }
    public string Code { get; set; } = "";
}

/// <summary>The papers with one index over a key, their three strings in a store type: a model for each context.</summary>
internal sealed class PaperContext(string storeType, Expression<Func<Paper, string>> key, string? connection = null) : DbContext
{
    public const string Index = "ix_probe";

    public static void Columns(ModelBuilder modelBuilder, string storeType) => modelBuilder.Entity<Paper>(paper =>
    {
        paper.ToTable("papers");
        paper.Property(x => x.Doc).HasColumnType(storeType);
        paper.Property(x => x.Other).HasColumnType(storeType);
        paper.Property(x => x.Maybe).HasColumnType(storeType);
    });

    protected override void OnConfiguring(DbContextOptionsBuilder options)
        => options.ConfigureWarnings(w => w.Ignore(CoreEventId.ManyServiceProvidersCreatedWarning))
            .UseNpgsql(connection ?? "Host=localhost;Database=schemakit_tests", o => o.UseSchemaKit())
            .ReplaceService<IModelCacheKeyFactory, PerContext>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        Columns(modelBuilder, storeType);
        modelBuilder.Entity<Paper>().DeclarePostgres(pg => [pg.BTree(key, name: Index)]);
    }

    /// <summary>The template the key is once the model is finalized.</summary>
    public string Stored()
        => ((KeyTarget.Template)((PgIndex.BTree)this.GetService<IDesignTimeModel>().Model.FindEntityType(typeof(Paper))!.FindDeclaration<PgIndex>(Index)!).Keys[0].Target).Sql.ToString();

    /// <summary>The statement that creates the index.</summary>
    public string Statement()
        => this.GetService<IMigrationsModelDiffer>().GetDifferences(null, this.Relational()).Sql().Single(sql => sql.Contains(Index, StringComparison.Ordinal));

    private sealed class PerContext : IModelCacheKeyFactory
    {
        public object Create(DbContext context, bool designTime) => (context.ContextId.InstanceId, designTime);
    }
}
