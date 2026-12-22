using EFCore.ComplexIndexes;
using EFCore.ComplexIndexes.SqlServer;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Design;

namespace Legacy5xSqlServer.Leaving;

// Filters 5.6.0 scaffolds and a declaration of CodoMetis.EFCore.SchemaKit is refused for
// (CodoMetis.EFCore.SchemaKit#545, #540): a project that holds one of these has to get off it all
// the same. One entity type for each, so that a test can ask about one at a time.

public sealed class LeavingContext(DbContextOptions<LeavingContext> options) : DbContext(options)
{
    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        LeavingTables.Build(modelBuilder);

        modelBuilder.Entity<BrokenString>().HasComplexIndex(x => x.DepotId, filter: "[Tag] <> N'a\nb'", indexName: "ix_broken_string");
        modelBuilder.Entity<BatchLine>().HasComplexIndex(x => x.DepotId, filter: "[DepotId] > 1 /*\nGO\n*/ AND [DepotId] < 9", indexName: "ix_batch_line");
        modelBuilder.Entity<ContinuedLine>().HasComplexIndex(x => x.DepotId, filter: "[DepotId] > 1 /* \\\n */ AND [DepotId] < 9", indexName: "ix_continued_line");
        modelBuilder.Entity<WordsOfADrop>().HasComplexIndex(x => x.DepotId, filter: "[DepotId] > 1 /* drop if exists */", indexName: "ix_words_of_a_drop");
        modelBuilder.Entity<Terminated>().HasComplexIndex(x => x.DepotId, filter: "[Tag] IS NULL;", indexName: "ix_terminated");
    }
}

public sealed class LeavingContextFactory : IDesignTimeDbContextFactory<LeavingContext>
{
    public LeavingContext CreateDbContext(string[] args)
        => new(new DbContextOptionsBuilder<LeavingContext>()
            .UseSqlServer("Server=localhost;Database=legacy5x;TrustServerCertificate=True")
            .UseSqlServerComplexIndexes()
            .Options);
}
