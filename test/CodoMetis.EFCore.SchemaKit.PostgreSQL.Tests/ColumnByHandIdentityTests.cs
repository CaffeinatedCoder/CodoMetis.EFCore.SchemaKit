using CodoMetis.EFCore.SchemaKit.PostgreSQL.Tests.Harness;
using Microsoft.EntityFrameworkCore;

namespace CodoMetis.EFCore.SchemaKit.PostgreSQL.Tests;

/// <summary>A key and an element as a column, and as SQL written by hand that is that one column.</summary>
public static class ColumnByHandModels
{
    private static Microsoft.EntityFrameworkCore.Metadata.Builders.EntityTypeBuilder<RoleGrant> Grants(ModelBuilder modelBuilder, bool renamed)
    {
        var grants = modelBuilder.Entity<RoleGrant>().ToTable("role_grants");
        if (renamed) grants.Property(x => x.GranteeId).HasColumnName("grantee");
        return grants;
    }

    public sealed class KeyByColumn : ITestModel
    {
        public static void Build(ModelBuilder modelBuilder) => Grants(modelBuilder, renamed: false).DeclarePostgres(pg => [pg.BTree([pg.Key(x => x.GranteeId)], name: "ix_g")]);
    }

    public sealed class KeyByHand : ITestModel
    {
        public static void Build(ModelBuilder modelBuilder)
            => Grants(modelBuilder, renamed: false).DeclarePostgres(pg => [pg.BTree([pg.Key(x => Sql.Raw<int>("\"GranteeId\""))], name: "ix_g")]);
    }

    public sealed class KeyByColumnRenamed : ITestModel
    {
        public static void Build(ModelBuilder modelBuilder) => Grants(modelBuilder, renamed: true).DeclarePostgres(pg => [pg.BTree([pg.Key(x => x.GranteeId)], name: "ix_g")]);
    }

    public sealed class KeyByHandRenamed : ITestModel
    {
        public static void Build(ModelBuilder modelBuilder)
            => Grants(modelBuilder, renamed: true).DeclarePostgres(pg => [pg.BTree([pg.Key(x => Sql.Raw<int>("\"GranteeId\""))], name: "ix_g")]);
    }

    public sealed class ElementByColumn : ITestModel
    {
        public static void Build(ModelBuilder modelBuilder)
            => Grants(modelBuilder, renamed: false).DeclarePostgres(pg => [pg.Exclusion(pg.Equal(x => x.GranteeId).Overlaps(x => x.Period), name: "ex_g")]);
    }

    public sealed class ElementByHand : ITestModel
    {
        public static void Build(ModelBuilder modelBuilder)
            => Grants(modelBuilder, renamed: false).DeclarePostgres(pg => [pg.Exclusion(pg.Equal(x => Sql.Raw<int>("\"GranteeId\"")).Overlaps(x => x.Period), name: "ex_g")]);
    }

    public sealed class ElementByColumnRenamed : ITestModel
    {
        public static void Build(ModelBuilder modelBuilder)
            => Grants(modelBuilder, renamed: true).DeclarePostgres(pg => [pg.Exclusion(pg.Equal(x => x.GranteeId).Overlaps(x => x.Period), name: "ex_g")]);
    }

    public sealed class ElementByHandRenamed : ITestModel
    {
        public static void Build(ModelBuilder modelBuilder)
            => Grants(modelBuilder, renamed: true).DeclarePostgres(pg => [pg.Exclusion(pg.Equal(x => Sql.Raw<int>("\"GranteeId\"")).Overlaps(x => x.Period), name: "ex_g")]);
    }
}

/// <summary>
/// What makes two declarations the same object, for a key or an element that is one column (#256).
/// PostgreSQL keeps <c>("GranteeId")</c> as the column it is: an index on the column and one on
/// SQL written by hand that is that column are one index in its catalog. A descriptor holds a
/// key as its column or its expression without the parentheses a statement puts around an
/// expression, so the two are one object to the planner too, and a model that changes from one
/// to the other scaffolds nothing. Before, the parentheses were part of what was compared, and
/// the diff was a drop and a create of an index the database held unchanged.
/// </summary>
[TestClass]
public sealed class ColumnByHandIdentityTests
{
    [TestMethod]
    public void A_key_that_is_a_column_and_SQL_by_hand_that_is_that_column_are_one_index()
    {
        CollectionAssert.AreEqual(Array.Empty<string>(), Contexts.Diff<ColumnByHandModels.KeyByColumn, ColumnByHandModels.KeyByHand>().Shape());
        CollectionAssert.AreEqual(Array.Empty<string>(), Contexts.Diff<ColumnByHandModels.KeyByHand, ColumnByHandModels.KeyByColumn>().Shape());
    }

    [TestMethod]
    public void An_element_that_is_a_column_and_SQL_by_hand_that_is_that_column_are_one_constraint()
    {
        CollectionAssert.AreEqual(Array.Empty<string>(), Contexts.Diff<ColumnByHandModels.ElementByColumn, ColumnByHandModels.ElementByHand>().Shape());
        CollectionAssert.AreEqual(Array.Empty<string>(), Contexts.Diff<ColumnByHandModels.ElementByHand, ColumnByHandModels.ElementByColumn>().Shape());
    }

    /// <summary>The statement still says which of the two was declared: a column bare, SQL written by hand in parentheses of its own.</summary>
    [TestMethod]
    public void Each_is_created_as_it_was_written()
    {
        CollectionAssert.Contains(Contexts.Diff<Models.Bare, ColumnByHandModels.KeyByColumn>().Sql(), """CREATE INDEX ix_g ON role_grants ("GranteeId");""");
        CollectionAssert.Contains(Contexts.Diff<Models.Bare, ColumnByHandModels.KeyByHand>().Sql(), """CREATE INDEX ix_g ON role_grants (("GranteeId"));""");
    }

    /// <summary>
    /// What they are not alike in is what they read, which decides what a rename of the column
    /// does. The column follows the rename and nothing is written for the index. SQL written by
    /// hand reads the whole table and goes on saying the old name, so the object is rebuilt
    /// around the rename: the create names a column that is gone, and the migration fails when
    /// it is applied (42703) until the SQL is changed, as for any SQL written by hand (#209).
    /// </summary>
    [TestMethod]
    public void A_rename_of_the_column_is_followed_by_the_column_and_rebuilds_the_SQL_by_hand()
    {
        static void Shaped<TFrom, TTo>(params string[] expected) where TFrom : ITestModel where TTo : ITestModel
        {
            var shape = Contexts.Diff<TFrom, TTo>().Shape();
            CollectionAssert.AreEqual(expected, shape, string.Join(" | ", shape));
        }

        Shaped<ColumnByHandModels.KeyByColumn, ColumnByHandModels.KeyByColumnRenamed>("RenameColumnOperation");
        Shaped<ColumnByHandModels.KeyByHand, ColumnByHandModels.KeyByHandRenamed>(
            "DROP INDEX ix_g;", "RenameColumnOperation", """CREATE INDEX ix_g ON role_grants (("GranteeId"));""");

        Shaped<ColumnByHandModels.ElementByColumn, ColumnByHandModels.ElementByColumnRenamed>("RenameColumnOperation");
        // The create is one more object the migration makes, so the extension it needs is ensured again.
        Shaped<ColumnByHandModels.ElementByHand, ColumnByHandModels.ElementByHandRenamed>(
            "CREATE EXTENSION IF NOT EXISTS btree_gist;",
            "ALTER TABLE role_grants DROP CONSTRAINT ex_g;",
            "RenameColumnOperation",
            """ALTER TABLE role_grants ADD CONSTRAINT ex_g EXCLUDE USING gist (("GranteeId") WITH =, "Period" WITH &&);""");
    }
}
