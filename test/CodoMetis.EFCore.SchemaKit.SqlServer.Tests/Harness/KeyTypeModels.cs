using Microsoft.EntityFrameworkCore;

namespace CodoMetis.EFCore.SchemaKit.SqlServer.Tests.Harness;

/// <summary>The models of a key whose type the model does not say (#405), which the offline and the live tests both read.</summary>
public static class KeyTypeModels
{
    /// <summary>A key on a computed string that states no length: <c>nvarchar(max)</c> to EF Core, and what its expression is to the server.</summary>
    public sealed class ByAComputedColumn : ITestModel
    {
        public static void Build(ModelBuilder modelBuilder) => Computed(modelBuilder, "[Title] + N'!'");
    }

    /// <summary>The same over an expression that is <c>nvarchar(max)</c> to the server too.</summary>
    public sealed class ByAComputedColumnWithoutALength : ITestModel
    {
        public static void Build(ModelBuilder modelBuilder) => Computed(modelBuilder, "CAST([Title] AS nvarchar(max))");
    }

    private static void Computed(ModelBuilder modelBuilder, string sql)
    {
        var tickets = Tickets.Table(modelBuilder);
        tickets.Property(x => x.Tag).HasComputedColumnSql(sql, stored: true).Metadata.SetMaxLength(null);
        tickets.DeclareSqlServer(ss => [ss.Nonclustered(x => x.Tag, name: "IX_tagged")]);
    }

    /// <summary>An index on a table another tool creates, whose string states no length in this model.</summary>
    public sealed class OnAnExcludedTable : ITestModel
    {
        public static void Build(ModelBuilder modelBuilder)
            => modelBuilder.Entity<Customer>().ToTable("Customers", table => table.ExcludeFromMigrations()).DeclareSqlServer(ss => [ss.Nonclustered(x => x.Name)]);
    }
}
