using EFCore.ComplexIndexes;
using EFCore.ComplexIndexes.PostgreSQL;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Design;

namespace Legacy5x;

// A temporal foreign key, whose snapshot SchemaKit does not read (#478), and the way over 5.6.0: the
// second migration takes the foreign key out and leaves the constraint it references. Both are
// 5.6.0's own. LEGACY5X_FOREIGN_KEY_STEP says which model is scaffolded.

public sealed class ForeignKeyContext(DbContextOptions<ForeignKeyContext> options) : DbContext(options)
{
    private static readonly bool Removed = Environment.GetEnvironmentVariable("LEGACY5X_FOREIGN_KEY_STEP") == "2";

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<Opening>().ToTable("Opening").HasTemporalConstraint(x => x.RoomId, x => x.Open);

        modelBuilder.Entity<Visit>().ToTable("Visit");
        if (!Removed)
            modelBuilder.Entity<Visit>().HasTemporalForeignKey<Visit, Opening>(x => x.RoomId, x => x.During, x => x.RoomId, x => x.Open);
    }
}

public sealed class ForeignKeyContextFactory : IDesignTimeDbContextFactory<ForeignKeyContext>
{
    public ForeignKeyContext CreateDbContext(string[] args)
        => new(new DbContextOptionsBuilder<ForeignKeyContext>()
            .UseNpgsql("Host=localhost;Database=legacy5x")
            .UseNpgsqlComplexIndexes()
            .Options);
}
