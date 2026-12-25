using CodoMetis.EFCore.SchemaKit.SqlServer.Tests.Harness;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Metadata;
using Microsoft.EntityFrameworkCore.Migrations;

namespace CodoMetis.EFCore.SchemaKit.SqlServer.Tests;

public static class DefaultConstraintModels
{
    private static void Native(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<Order>().ToTable("Orders", table => table.HasCheckConstraint("CK_Orders_Total", "[Total] >= 0")).Property(x => x.Total).HasPrecision(18, 2).HasDefaultValue(0m);
        modelBuilder.Entity<Invoice>().ToTable("Invoices").ComplexProperty(x => x.Billing);
    }

    /// <summary>Every default named by EF Core, and one in another schema whose name the model states.</summary>
    public sealed class EveryDefaultNamed : ITestModel
    {
        public static void Build(ModelBuilder modelBuilder)
        {
            modelBuilder.UseNamedDefaultConstraints();
            Native(modelBuilder);
            modelBuilder.Entity<Ticketed>().ToTable("Tickets", "billing").Property(x => x.Number).HasDefaultValueSql("7", "DF_seven");
        }
    }

    /// <summary>A default the server names.</summary>
    public sealed class NoDefaultNamed : ITestModel
    {
        public static void Build(ModelBuilder modelBuilder) => Native(modelBuilder);
    }

    private static void Drawn(ModelBuilder modelBuilder, string name, string? schema = null)
    {
        modelBuilder.HasSequence<int>("Numbers");
        Native(modelBuilder);
        modelBuilder.Entity<Ticketed>().ToTable("Tickets", schema).Metadata
            .Declare([new DrawnNumber { Name = name, Column = nameof(Ticketed.Number), Sequence = "Numbers" }]);
    }

    /// <summary>A declared default of another table under the name EF Core gives its own.</summary>
    public sealed class UnderTheNameOfOne : ITestModel
    {
        public static void Build(ModelBuilder modelBuilder)
        {
            modelBuilder.UseNamedDefaultConstraints();
            Drawn(modelBuilder, "DF_Orders_Total");
        }
    }

    /// <summary>The control: the same model, whose default the server names.</summary>
    public sealed class UnderANameNothingHas : ITestModel
    {
        public static void Build(ModelBuilder modelBuilder) => Drawn(modelBuilder, "DF_Orders_Total");
    }

    /// <summary>The same name in another schema.</summary>
    public sealed class UnderItInAnotherSchema : ITestModel
    {
        public static void Build(ModelBuilder modelBuilder)
        {
            modelBuilder.UseNamedDefaultConstraints();
            Drawn(modelBuilder, "DF_Orders_Total", "billing");
        }
    }
}

/// <summary>
/// A default constraint with a name is an object of its schema on SQL Server and the kernel has no
/// word for it: the dialect says which names its provider's model takes beyond the kernel's list
/// (#392). The declared object is a default of the tests' own, since an index, the one kind this
/// package has, is named within its table. That the server refuses what is refused here is
/// <c>SqlServerDialectLiveTests</c>'.
/// </summary>
[TestClass]
[DoNotParallelize]
public sealed class SqlServerDefaultConstraintTests
{
    [TestMethod]
    public void A_declared_object_under_the_name_of_a_default_constraint_is_SK1001_on_either_side()
    {
        using var taken = SequenceContexts.Of<DefaultConstraintModels.UnderTheNameOfOne>();
        var differ = taken.GetService<IMigrationsModelDiffer>();

        foreach (var diff in new Action[] { () => differ.GetDifferences(null, taken.Relational()), () => differ.GetDifferences(taken.Relational(), null) })
        {
            var collision = (SchemaDiagnostic.NameCollision)Assert.ThrowsExactly<SchemaValidationException>(diff).Diagnostics.Single();
            Assert.AreEqual("SK1001", collision.Id);
            Assert.AreEqual("DF_Orders_Total", collision.Name);
            Assert.AreEqual("Test.DrawnNumber default 'DF_Orders_Total' on CodoMetis.EFCore.SchemaKit.SqlServer.Tests.Harness.Ticketed", collision.First);
            Assert.AreEqual("the default constraint 'DF_Orders_Total' of 'Orders'", collision.Second);
        }

        // The controls: a default the server names takes no name the model has, and neither does
        // one of another schema.
        foreach (var free in new DbContext[] { SequenceContexts.Of<DefaultConstraintModels.UnderANameNothingHas>(), SequenceContexts.Of<DefaultConstraintModels.UnderItInAnotherSchema>() })
            using (free) Assert.IsNotEmpty(free.GetService<IMigrationsModelDiffer>().GetDifferences(null, free.Relational()));
    }

    /// <summary>The names the dialect claims are the ones the provider's generator writes, each in its table's schema.</summary>
    [TestMethod]
    public void What_the_dialect_claims_is_what_the_generator_names()
    {
        using var named = Contexts.Of<DefaultConstraintModels.EveryDefaultNamed>();
        CollectionAssert.AreEquivalent(
            new[]
            {
                "DF_Orders_Total in schema '': the default constraint 'DF_Orders_Total' of 'Orders'",
                "DF_seven in schema 'billing': the default constraint 'DF_seven' of 'billing.Tickets'",
            },
            Claimed(named));
        var script = named.Database.GenerateCreateScript();
        StringAssert.Contains(script, "CONSTRAINT [DF_Orders_Total] DEFAULT");
        StringAssert.Contains(script, "CONSTRAINT [DF_seven] DEFAULT");

        using var unnamed = Contexts.Of<DefaultConstraintModels.NoDefaultNamed>();
        Assert.IsEmpty(Claimed(unnamed));
        Assert.IsFalse(unnamed.Database.GenerateCreateScript().Contains("DF_", StringComparison.Ordinal));

        static List<string> Claimed(DbContext context) => [.. context.Dialect().ProviderClaims(context.Relational()).Select(claimed =>
        {
            Assert.AreSame(SqlServerNameKinds.SchemaObject, claimed.Claim.Kind);
            return $"{claimed.Claim.Name.Name} in schema '{((SchemaScope.Schema)claimed.Claim.Scope).Name?.Name}': {claimed.Holder}";
        })];
    }
}
