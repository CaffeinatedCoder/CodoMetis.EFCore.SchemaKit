using CodoMetis.EFCore.SchemaKit.PostgreSQL;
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
        => modelBuilder.Entity<Invoice>().DeclarePostgres(pg =>
        [
            pg.BTree(x => x.Number, where: x => x.Amount > 0),
            pg.BTree(x => (int)x.Amount), // REFUSED: a decimal read as an int
        ]);
}
