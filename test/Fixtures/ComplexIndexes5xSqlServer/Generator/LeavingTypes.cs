using Microsoft.EntityFrameworkCore;

// Compiled twice: by the consumer of the published 5.6.0 that scaffolds ../ScaffoldedLeaving, and
// by the tests, which move the project on. Nothing here is 5.x's.
namespace Legacy5xSqlServer.Leaving;

public abstract class Note
{
    public int Id { get; set; }
    public int DepotId { get; set; }
    public string? Tag { get; set; }
}

public sealed class BrokenString : Note;

public sealed class BatchLine : Note;

public sealed class ContinuedLine : Note;

public sealed class WordsOfADrop : Note;

public sealed class Terminated : Note;

public static class LeavingTables
{
    public static void Build(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<BrokenString>().ToTable("broken_strings").Property(x => x.Tag).HasMaxLength(40);
        modelBuilder.Entity<BatchLine>().ToTable("batch_lines").Property(x => x.Tag).HasMaxLength(40);
        modelBuilder.Entity<ContinuedLine>().ToTable("continued_lines").Property(x => x.Tag).HasMaxLength(40);
        modelBuilder.Entity<WordsOfADrop>().ToTable("words_of_a_drop").Property(x => x.Tag).HasMaxLength(40);
        modelBuilder.Entity<Terminated>().ToTable("terminated").Property(x => x.Tag).HasMaxLength(40);
    }
}
