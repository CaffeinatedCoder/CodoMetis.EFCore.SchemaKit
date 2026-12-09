using CodoMetis.EFCore.SchemaKit.SqlServer;
using Microsoft.EntityFrameworkCore;

namespace Refused;

public sealed class Invoice
{
    public int Id { get; set; }
    public int Number { get; set; }
    public decimal Amount { get; set; }
}

public sealed class Context(DbContextOptions<Context> options) : DbContext(options)
{
    protected override void OnModelCreating(ModelBuilder modelBuilder)
        => modelBuilder.Entity<Invoice>().DeclareSqlServer(ss =>
        [
            ss.Nonclustered(x => x.Number, where: x => x.Amount > 0),
            ss.Nonclustered(x => x.Id, where: x => (int)x.Amount == 2), // REFUSED: a decimal read as an int
        ]);
}
