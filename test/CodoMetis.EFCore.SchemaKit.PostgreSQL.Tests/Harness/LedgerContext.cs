using System.Linq.Expressions;
using CodoMetis.EFCore.SchemaKit.Tests.OverARow;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Metadata;
using Microsoft.EntityFrameworkCore.Migrations;

namespace CodoMetis.EFCore.SchemaKit.PostgreSQL.Tests.Harness;

/// <summary>The ledger with one index, a condition of one or a delete guard, handed over: a model for each context, not for its type.</summary>
internal sealed class LedgerContext(Func<PgSchema<Line>, IPgDeclaration<Line>>? index, string? connection = null) : DbContext
{
    public LedgerContext(Expression<Func<Line, bool>> condition, string? connection = null) : this(pg => pg.BTree(x => x.Id, where: condition, name: Index), connection)
    {
    }

    public const string Index = "ix_probe";

    protected override void OnConfiguring(DbContextOptionsBuilder options)
        => options.ConfigureWarnings(w => w.Ignore(CoreEventId.ManyServiceProvidersCreatedWarning))
            .UseNpgsql(connection ?? "Host=localhost;Database=schemakit_tests", o => o.UseSchemaKit())
            .ReplaceService<IModelCacheKeyFactory, PerContext>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        // What a guard calls.
        modelBuilder.DeclarePostgres(pg => [pg.RowConstraintFunction()]);
        modelBuilder.Entity<Line>(lines =>
        {
            lines.ToTable("lines");
            LedgerLines.Configure(lines);
            if (index is not null) lines.DeclarePostgres(pg => [index(pg)]);
        });
    }

    private PgIndex Declared => this.GetService<IDesignTimeModel>().Model.FindEntityType(typeof(Line))!.FindDeclaration<PgIndex>(Index)!;

    /// <summary>The template the condition is once the model is finalized.</summary>
    public string Stored() => Declared.Where!.Template.ToString();

    /// <summary>What the one key of a B-tree index is once the model is finalized.</summary>
    public KeyTarget StoredKey() => ((PgIndex.BTree)Declared).Keys[0].Target;

    /// <summary>The statement that creates the index or the guard.</summary>
    public string Statement()
        => this.GetService<IMigrationsModelDiffer>().GetDifferences(null, this.Relational()).Sql().Single(sql => sql.Contains(Index, StringComparison.Ordinal));

    private sealed class PerContext : IModelCacheKeyFactory
    {
        public object Create(DbContext context, bool designTime) => (context.ContextId.InstanceId, designTime);
    }
}
