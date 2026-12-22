using CodoMetis.EFCore.SchemaKit.PostgreSQL.Tests.Harness;
using CodoMetis.EFCore.SchemaKit.Tests.Harness;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Metadata;
using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.EntityFrameworkCore.Migrations.Operations;

namespace CodoMetis.EFCore.SchemaKit.PostgreSQL.Tests;

/// <summary>
/// A key that states the collation its column has anyway, beside one that states none (#285).
/// PostgreSQL gives a key its column's collation unasked, so the two are one index in its
/// catalog, and the descriptor does not keep them apart: a model that changes from one to the
/// other scaffolds nothing, from the model and from its snapshot, both ways. Before, the stated
/// collation was part of what was compared, and the diff was a drop and a create of an index
/// the database held unchanged. What the server says of each pair is
/// <see cref="Integration.PgIndexLiveTests" />'s.
/// </summary>
[TestClass]
[DoNotParallelize]
public sealed class PgIndexCollationTests
{
    private const string Drop = "DROP INDEX ix_n;";

    private static IRelationalModel Model(DbContext context) => context.Relational();

    private static IRelationalModel Snapshot(DbContext context)
    {
        var (snapshot, _) = Snapshots.Of(context);
        return context.GetService<IModelRuntimeInitializer>().Initialize(snapshot, designTime: true, validationLogger: null).GetRelationalModel();
    }

    /// <summary>Every diff between the two, from each model and from each snapshot, both ways.</summary>
    private static IEnumerable<(string Diff, IReadOnlyList<MigrationOperation> Operations)> Diffs<TOne, TOther>()
        where TOne : ITestModel
        where TOther : ITestModel
    {
        using var one = Contexts.Of<TOne>();
        using var other = Contexts.Of<TOther>();
        var differ = other.GetService<IMigrationsModelDiffer>();

        var sides = new (string Name, IRelationalModel Model, DbContext Context)[]
        {
            ($"{typeof(TOne).Name}", Model(one), one),
            ($"the snapshot of {typeof(TOne).Name}", Snapshot(one), one),
            ($"{typeof(TOther).Name}", Model(other), other),
            ($"the snapshot of {typeof(TOther).Name}", Snapshot(other), other),
        };

        foreach (var from in sides)
        foreach (var to in sides)
        {
            if (from.Context == to.Context) continue;
            yield return ($"{from.Name} to {to.Name}", differ.GetDifferences(from.Model, to.Model));
        }
    }

    private static void One<TOne, TOther>()
        where TOne : ITestModel
        where TOther : ITestModel
    {
        foreach (var (diff, operations) in Diffs<TOne, TOther>())
            Assert.AreEqual(0, operations.Count, $"{diff}: {string.Join(" | ", operations.Shape())}");
    }

    private static void Two<TOne, TOther>()
        where TOne : ITestModel
        where TOther : ITestModel
    {
        foreach (var (diff, operations) in Diffs<TOne, TOther>())
        {
            var shape = operations.Shape();
            Assert.AreEqual(2, shape.Count, $"{diff}: {string.Join(" | ", shape)}");
            Assert.AreEqual(Drop, shape[0], diff);
            StringAssert.StartsWith(shape[1], "CREATE INDEX ix_n ON role_grants (", diff);
        }
    }

    /// <summary><c>default</c> is the collation of a column of text that states none.</summary>
    [TestMethod]
    public void A_key_that_states_default_is_the_key_that_states_none()
        => One<IndexModels.ByNoteInItsColumnsCollation, IndexModels.ByNoteInTheDefaultCollation>();

    /// <summary>A column that states a collation has it, and a key that states the same has the column's own.</summary>
    [TestMethod]
    public void A_key_that_states_its_columns_collation_is_the_key_that_states_none()
        => One<IndexModels.CollatedByNote, IndexModels.CollatedByNoteInTheCollationC>();

    /// <summary>
    /// Either way the index is created as a key that states none, which the server gives the
    /// column's collation: a database built from either model holds the index the other declares.
    /// </summary>
    [TestMethod]
    public void A_key_in_its_columns_collation_is_created_without_one()
    {
        CollectionAssert.AreEqual(
            new[] { """CREATE INDEX ix_n ON role_grants ("Note");""" },
            Contexts.Diff<Models.Bare, IndexModels.ByNoteInTheDefaultCollation>().Sql());
        CollectionAssert.AreEqual(
            new[] { """CREATE INDEX ix_n ON role_grants ("Note");""" },
            Contexts.Diff<IndexModels.CollatedNote, IndexModels.CollatedByNoteInTheCollationC>().Sql());
    }

    private sealed class LongCollationOfTheColumns : ITestModel
    {
        public static void Build(ModelBuilder modelBuilder)
        {
            var grants = modelBuilder.Entity<RoleGrant>().ToTable("role_grants");
            grants.Property(x => x.Note).UseCollation(new string('c', 64));
            grants.DeclarePostgres(pg => [pg.BTree([pg.Key(x => x.Note!).Collate(new string('c', 64))], name: "ix_n")]);
        }
    }

    /// <summary>
    /// The fold does not pass over the dialect: a name the server would shorten is refused where
    /// the key states it, also when it is the column's own and the statement does not write it.
    /// </summary>
    [TestMethod]
    public void A_collation_the_server_would_shorten_is_refused_also_where_it_is_the_columns_own()
    {
        var refusal = Assert.ThrowsExactly<SchemaValidationException>(() => Contexts.Diff<Models.Bare, LongCollationOfTheColumns>());
        StringAssert.Contains(refusal.Message, "is 64 bytes long and PostgreSQL keeps 63");
    }

    // ── What stays another key ──

    /// <summary>A collation the column does not have is another index.</summary>
    [TestMethod]
    public void A_key_that_states_another_collation_is_rebuilt()
    {
        Two<IndexModels.ByNoteInItsColumnsCollation, IndexModels.ByNoteInTheCollationC>();
        Two<IndexModels.ByNoteInTheDefaultCollation, IndexModels.ByNoteInTheCollationC>();
        Two<IndexModels.CollatedByNote, IndexModels.CollatedByNoteInTheDefaultCollation>();
    }

    /// <summary>
    /// <c>default</c> is the column's own only where the column states none: on a column that
    /// states <c>C</c> it is another collation, and written as it was stated, a word PostgreSQL
    /// reserves in quotes (#284).
    /// </summary>
    [TestMethod]
    public void Default_on_a_column_that_states_a_collation_is_another_collation()
        => CollectionAssert.AreEqual(
            new[] { """CREATE INDEX ix_n ON role_grants ("Note" COLLATE "default");""" },
            Contexts.Diff<IndexModels.CollatedNote, IndexModels.CollatedByNoteInTheDefaultCollation>().Sql());

    /// <summary>
    /// A collation the model states for the database is not one the column states: a column
    /// without its own has <c>default</c>, which is another collation than the database's under
    /// its own name in the catalog.
    /// </summary>
    [TestMethod]
    public void The_databases_collation_is_not_the_columns_own()
        => Two<IndexModels.ByNoteInTheDatabaseCollatedModel, IndexModels.ByNoteInTheDatabasesCollation>();

    /// <summary>
    /// A column of the type <c>name</c> has the collation <c>C</c> where it states none, and
    /// <c>default</c> is another collation there. Only the types the server was asked about are
    /// folded.
    /// </summary>
    [TestMethod]
    public void Default_on_a_column_whose_type_has_another_collation_is_another_collation()
        => Two<IndexModels.NamedByNote, IndexModels.NamedByNoteInTheDefaultCollation>();

    /// <summary>
    /// A record: an expression's collation is the server's to work out, and is not known where
    /// the descriptor is made, so a stated <c>default</c> over one is another key, and the diff
    /// a drop and a create of an index the server holds as one. It fails when the two become one.
    /// </summary>
    [TestMethod]
    public void An_expression_that_states_the_collation_it_has_anyway_is_still_rebuilt()
        => Two<IndexModels.ByLowerNote, IndexModels.ByLowerNoteInTheDefaultCollation>();

    /// <summary>
    /// A record, decided with #285: SQL written by hand that is the column in parentheses of its
    /// own is an expression to the descriptor and the column to the catalog, which keeps
    /// <c>("GranteeId")</c> as the column. The diff is a rebuild that was not needed, as for an
    /// operator class that is the default of the key's type. It fails when the two become one.
    /// </summary>
    [TestMethod]
    public void SQL_by_hand_that_is_the_column_in_parentheses_of_its_own_is_still_rebuilt()
        => Two<IndexModels.ByGrantee, IndexModels.ByGranteeByHandInParentheses>();
}
