using CodoMetis.EFCore.SchemaKit.PostgreSQL.Tests.Harness;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Metadata;
using Microsoft.EntityFrameworkCore.Migrations;

namespace CodoMetis.EFCore.SchemaKit.PostgreSQL.Tests;

/// <summary>
/// One object under two declarations in a snapshot (#337). Two branches declare one index, one
/// with its default name and one that states it, under two keys; git merges both lines of the
/// snapshot without a conflict. The merged model is refused (SK1001) and one declaration is
/// kept, and the next diff paired one copy and dropped the other: the migration applied and left
/// no index, while the model and the new snapshot said there was one.
/// </summary>
[TestClass]
public sealed class DeclaredTwiceTests
{
    private const string Name = "IX_role_grants_GranteeId";

    /// <summary>What the merged snapshot holds: the index twice, each under its own key.</summary>
    public sealed class AfterTheMerge : ITestModel
    {
        public static void Build(ModelBuilder modelBuilder)
            => modelBuilder.Entity<RoleGrant>().ToTable("role_grants").DeclarePostgres(pg => [pg.BTree(x => x.GranteeId), pg.BTree(x => x.GranteeId, name: Name)]);
    }

    /// <summary>The model, with the declaration that was kept.</summary>
    public sealed class Kept : ITestModel
    {
        public static void Build(ModelBuilder modelBuilder)
            => modelBuilder.Entity<RoleGrant>().ToTable("role_grants").DeclarePostgres(pg => [pg.BTree(x => x.GranteeId, name: Name)]);
    }

    [TestMethod]
    public void A_snapshot_that_holds_one_object_twice_is_refused_both_ways()
    {
        using var snapshot = Contexts.Of<AfterTheMerge>();
        using var model = Contexts.Of<Kept>();
        Assert.AreEqual(2, snapshot.GetService<IDesignTimeModel>().Model.FindEntityType(typeof(RoleGrant))!.GetDeclarations<PgIndex>().Count, "the premise: two declarations");

        var differ = model.GetService<IMigrationsModelDiffer>();
        foreach (var (from, to, way) in new[] { (snapshot.Relational(), model.Relational(), "Up"), (model.Relational(), snapshot.Relational(), "Down") })
        {
            var refused = Assert.ThrowsExactly<InvalidOperationException>(() => differ.GetDifferences(from, to), way);
            StringAssert.Contains(refused.Message, $"declares the object '{Name}' twice", way);
            StringAssert.Contains(refused.Message, "delete one of the two annotations from the snapshot", way);
        }
    }

    /// <summary>The control: the snapshot as the model writes it diffs to nothing.</summary>
    [TestMethod]
    public void The_snapshot_with_one_declaration_is_no_migration()
    {
        using var model = Contexts.Of<Kept>();
        Assert.IsEmpty(model.GetService<IMigrationsModelDiffer>().GetDifferences(model.Relational(), model.Relational()));
    }
}
