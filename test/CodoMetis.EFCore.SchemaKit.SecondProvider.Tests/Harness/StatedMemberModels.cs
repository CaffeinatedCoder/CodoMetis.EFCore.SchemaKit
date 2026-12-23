using CodoMetis.EFCore.SchemaKit.SecondProvider.Tests.Sqlite;
using CodoMetis.EFCore.SchemaKit.SecondProvider.Tests.SqlServer;
using Microsoft.EntityFrameworkCore;

namespace CodoMetis.EFCore.SchemaKit.SecondProvider.Tests.Harness;

/// <summary>
/// Members of a JSON document whose column type the model states (issue 553), in a class of this
/// namespace: a snapshot names the context's model, and the compiled one looks for it here.
/// </summary>
public static class StatedMemberModels
{
    public sealed class BigAsADecimal : ITestModel
    {
        public static void Build(ModelBuilder modelBuilder) => Stated(modelBuilder, "decimal");
    }

    public sealed class BigAsTheWholeDecimal : ITestModel
    {
        public static void Build(ModelBuilder modelBuilder) => Stated(modelBuilder, "decimal(20,0)");
    }

    public sealed class PriceWithNoScale : ITestModel
    {
        public static void Build(ModelBuilder modelBuilder) => Priced(modelBuilder, null);
    }

    public sealed class PriceWithNoScaleStated : ITestModel
    {
        public static void Build(ModelBuilder modelBuilder) => Priced(modelBuilder, "decimal(12,0)");
    }

    private static void Priced(ModelBuilder modelBuilder, string? type)
    {
        var holders = JsonMemberParityTests.Holders(modelBuilder);
        holders.ComplexProperty(x => x.Prefs, prefs =>
        {
            var price = prefs.Property(x => x.Price).HasPrecision(12, 0);
            if (type is not null) price.HasColumnType(type);
        });
        holders.DeclareProbe([new ProbeIndex(["Name"]) { Name = "IX_price", Where = new Predicate(SqlTemplate.FromPlaceholders("{Prefs.Price} > 5")) }]);
    }

    private static void Stated(ModelBuilder modelBuilder, string type)
    {
        var holders = JsonMemberParityTests.Holders(modelBuilder);
        holders.ComplexProperty(x => x.Prefs, prefs => prefs.Property(x => x.Big).HasColumnType(type));
        holders.DeclareProbe([new ProbeIndex(["Name"]) { Name = "IX_big", Where = new Predicate(SqlTemplate.FromPlaceholders("{Prefs.Big} > 5")) }]);
    }

    private static void Stated(ModelBuilder modelBuilder)
        => JsonMemberParityTests.Holders(modelBuilder).ComplexProperty(x => x.Prefs, prefs =>
        {
            prefs.Property(x => x.Rank).HasColumnType("bigint");
            prefs.Property(x => x.Price).HasColumnType("decimal(12,4)");
        });

    public sealed class StatedOnSqlServer : ITestModel
    {
        public static void Build(ModelBuilder modelBuilder)
        {
            Stated(modelBuilder);
            JsonMemberParityTests.Holders(modelBuilder).DeclareProbe(
            [
                new ProbeIndex(["Name"]) { Name = "IX_rank", Where = new Predicate(SqlTemplate.FromPlaceholders("{Prefs.Rank} > 5")) },
                new ProbeIndex(["Name"]) { Name = "IX_price", Where = new Predicate(SqlTemplate.FromPlaceholders("{Prefs.Price} > 5")) },
            ]);
        }
    }

    public sealed class StatedOnSqlite : ITestModel
    {
        public static void Build(ModelBuilder modelBuilder)
        {
            Stated(modelBuilder);
            JsonMemberParityTests.Holders(modelBuilder).DeclareProbe([new ProbeSqliteIndex(new KeyTarget.Column("Prefs.Rank")) { Name = "IX_rank" }]);
        }
    }
}
