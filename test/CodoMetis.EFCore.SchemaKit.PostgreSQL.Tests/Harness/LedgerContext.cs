using System.Linq.Expressions;
using CodoMetis.EFCore.SchemaKit.Tests.OverARow;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Metadata;
using Microsoft.EntityFrameworkCore.Migrations;

namespace CodoMetis.EFCore.SchemaKit.PostgreSQL.Tests.Harness;

/// <summary>The ledger with one index whose condition is a lambda handed over: a model for each context, not for its type.</summary>
internal sealed class LedgerContext(Expression<Func<Line, bool>>? condition, string? connection = null) : DbContext
{
    public const string Index = "ix_probe";

    protected override void OnConfiguring(DbContextOptionsBuilder options)
        => options.ConfigureWarnings(w => w.Ignore(CoreEventId.ManyServiceProvidersCreatedWarning))
            .UseNpgsql(connection ?? "Host=localhost;Database=schemakit_tests", o => o.UseSchemaKit())
            .ReplaceService<IModelCacheKeyFactory, PerContext>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
        => modelBuilder.Entity<Line>(lines =>
        {
            lines.ToTable("lines");
            LedgerLines.Configure(lines);
            if (condition is not null) lines.DeclarePostgres(pg => [pg.BTree(x => x.Id, where: condition, name: Index)]);
        });

    /// <summary>The template the declaration holds once the model is finalized.</summary>
    public string Stored() => this.GetService<IDesignTimeModel>().Model.FindEntityType(typeof(Line))!.FindDeclaration<PgIndex>(Index)!.Where!.Template.ToString();

    /// <summary>The statement that creates the index.</summary>
    public string Statement()
        => this.GetService<IMigrationsModelDiffer>().GetDifferences(null, this.Relational()).Sql().Single(sql => sql.Contains(Index, StringComparison.Ordinal));

    private sealed class PerContext : IModelCacheKeyFactory
    {
        public object Create(DbContext context, bool designTime) => (context.ContextId.InstanceId, designTime);
    }
}
