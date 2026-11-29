using System.Linq.Expressions;
using CodoMetis.EFCore.SchemaKit.PostgreSQL.Tests.Harness;
using CodoMetis.EFCore.SchemaKit.Tests.Harness;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Metadata;
using Microsoft.EntityFrameworkCore.Migrations;

namespace CodoMetis.EFCore.SchemaKit.PostgreSQL.Tests;

/// <summary>
/// A member of a value object whose converter stores it under a conversion (issue 272). A
/// value compared with a member is written as it is, by the provider's spelling, where a value
/// compared with the property is written by the mapping, through the converter. So where the
/// conversion changes the value, <c>r => (int)r.Value</c> over a decimal, the stored condition
/// compared a value the column never holds: <c>x.Rating.Value == 2.5m</c> was
/// <c>"Rating" = 2.5</c> on a column of integers, true of no row. Such a member is refused,
/// with the comparison on the property named; a member under a conversion that keeps every
/// value stays the column, and its text stays the translator's.
/// </summary>
[TestClass]
public sealed class ConvertedMemberTests
{
    private interface ICondition
    {
        static abstract Expression<Func<Review, bool>> Where { get; }
    }

    private sealed class With<TCondition> : ITestModel
        where TCondition : ICondition
    {
        public static void Build(ModelBuilder modelBuilder)
            => Reviews.Converted(modelBuilder.Entity<Review>().DeclarePostgres(pg => [pg.Exclusion(pg.Overlaps(x => x.During), where: TCondition.Where, name: "by_condition")]));
    }

    // The rows of the issue, through the member.
    private sealed class RatingIs : ICondition
    {
        public static Expression<Func<Review, bool>> Where => x => x.Rating.Value == 2.5m;
    }

    private sealed class RatingAbove : ICondition
    {
        public static Expression<Func<Review, bool>> Where => x => x.Rating.Value > 2.5m;
    }

    private sealed class CountAbove : ICondition
    {
        public static Expression<Func<Review, bool>> Where => x => x.Count.Value > 5u;
    }

    // Through a property that can be null, whose converter is written on the property.
    private sealed class MaybeIsNot : ICondition
    {
        public static Expression<Func<Review, bool>> Where => x => x.Maybe!.Value.Value != 2.5m;
    }

    // A float as a double, a char as its number, and a type with an operator of its own.
    private sealed class ShareIs : ICondition
    {
        public static Expression<Func<Review, bool>> Where => x => x.Share.Value == 0.1f;
    }

    private sealed class GradeIs : ICondition
    {
        public static Expression<Func<Review, bool>> Where => x => x.Grade.Value == 'A';
    }

    private sealed class ShelfIs : ICondition
    {
        public static Expression<Func<Review, bool>> Where => x => x.Shelf.Value == new ReviewStars(2);
    }

    // The member's path in SQL written by hand.
    private sealed class ByHand : ICondition
    {
        public static Expression<Func<Review, bool>> Where => x => Sql.Raw<bool>("{Rating.Value} > 2");
    }

    // The same comparisons on the property.
    private sealed class RatingIsOnTheProperty : ICondition
    {
        public static Expression<Func<Review, bool>> Where => x => x.Rating == new ReviewRating(2.5m);
    }

    private sealed class MaybeIsNotOnTheProperty : ICondition
    {
        public static Expression<Func<Review, bool>> Where => x => x.Maybe != new ReviewRating(2.5m);
    }

    private sealed class ShareIsOnTheProperty : ICondition
    {
        public static Expression<Func<Review, bool>> Where => x => x.Share == new ReviewShare(0.1f);
    }

    private sealed class GradeIsOnTheProperty : ICondition
    {
        public static Expression<Func<Review, bool>> Where => x => x.Grade == new ReviewGrade('A');
    }

    private sealed class ShelfIsOnTheProperty : ICondition
    {
        public static Expression<Func<Review, bool>> Where => x => x.Shelf == new ReviewShelf(new ReviewStars(2));
    }

    private sealed class KeyThroughTheMember : ITestModel
    {
        public static void Build(ModelBuilder modelBuilder) => Reviews.Converted(modelBuilder.Entity<Review>().DeclarePostgres(pg => [pg.BTree(x => x.Rating.Value)]));
    }

    private static string Refused<TCondition>()
        where TCondition : ICondition
    {
        using var context = Contexts.Of<With<TCondition>>();
        return Assert.ThrowsExactly<InvalidOperationException>(() => context.GetService<IDesignTimeModel>().Model).Message;
    }

    /// <summary>What the condition is bound to, and what EF Core writes for the same lambda in a query.</summary>
    private static (string Bound, string Query) Bound<TCondition>()
        where TCondition : ICondition
    {
        using var context = Contexts.Of<With<TCondition>>();
        var bound = context.GetService<IDesignTimeModel>().Model.FindEntityType(typeof(Review))!.FindDeclaration<PgExclusion>("by_condition")!.Where!.Template.ToString();
        return (bound, Where(context, TCondition.Where));
    }

    private static string Where(DbContext context, Expression<Func<Review, bool>> condition)
    {
        var query = context.Set<Review>().Where(condition).ToQueryString();
        return query[(query.IndexOf("WHERE ", StringComparison.Ordinal) + 6)..].Trim();
    }

    /// <summary>
    /// The issue's rows. Each was taken: <c>= 2.5</c> and <c>&gt; 2.5</c> against a column that
    /// holds 2, and <c>&gt; 5</c> for a count that is stored as another number above
    /// <c>int.MaxValue</c>. The model fails to build, and the message names the conversion and
    /// what to write.
    /// </summary>
    [TestMethod]
    public void A_condition_through_a_member_stored_under_a_conversion_that_changes_it_is_refused_when_the_model_is_built()
    {
        (string Refusal, string Property, string Conversion)[] refused =
        [
            (Refused<RatingIs>(), "Rating", "Decimal to Int32"),
            (Refused<RatingAbove>(), "Rating", "Decimal to Int32"),
            (Refused<CountAbove>(), "Count", "UInt32 to Int32"),
            (Refused<MaybeIsNot>(), "Maybe", "Decimal to Int32"),
            (Refused<ShareIs>(), "Share", "Single to Double"),
            (Refused<GradeIs>(), "Grade", "Char to Int32"),
            (Refused<ShelfIs>(), "Shelf", "ReviewStars to Int32"),
            (Refused<ByHand>(), "Rating", "Decimal to Int32"),
        ];

        foreach (var (refusal, property, conversion) in refused)
        {
            StringAssert.StartsWith(refusal, $"The path '{property}.Value' on Review goes past the property '{property}' to 'Value'.");
            StringAssert.Contains(refusal, $"the value converter of '{property}' stores it converted from {conversion}, which does not keep every value");
            StringAssert.Contains(refusal, $"x.{property} compared by == or != with a value of the property's own type, which is written as the column stores it");
            StringAssert.Contains(refusal, $"for anything else SQL with the property's path, Sql.Raw<T>(\"… {{{property}}} …\")");
        }
    }

    /// <summary>
    /// What the refusal names is taken, and is what EF Core's query writes for the same lambda:
    /// the mapping converts the value as the converter converts the column's. Each is the
    /// condition the lambda through the member was not: <c>= 2</c> where it was <c>= 2.5</c>,
    /// the double a float is where it was <c>0.1</c>, and a number where it was a character.
    /// </summary>
    [TestMethod]
    public void The_comparison_on_the_property_is_written_as_the_column_stores_it()
    {
        Assert.AreEqual(("{Rating} = 2", "r.\"Rating\" = 2"), Bound<RatingIsOnTheProperty>());
        Assert.AreEqual(("({Maybe} <> 2 OR {Maybe} IS NULL)", "r.\"Maybe\" <> 2 OR r.\"Maybe\" IS NULL"), Bound<MaybeIsNotOnTheProperty>());
        Assert.AreEqual(("{Share} = 0.10000000149011612", "r.\"Share\" = 0.10000000149011612"), Bound<ShareIsOnTheProperty>());
        Assert.AreEqual(("{Grade} = 65", "r.\"Grade\" = 65"), Bound<GradeIsOnTheProperty>());
        Assert.AreEqual(("{Shelf} = 2", "r.\"Shelf\" = 2"), Bound<ShelfIsOnTheProperty>());
    }

    /// <summary>
    /// A key that is such a member by itself holds no value, so the model is built; the path is
    /// refused where it becomes a column, in <c>migrations add</c>, as a key behind a converter
    /// that names no member is (issue 248).
    /// </summary>
    [TestMethod]
    public void A_key_that_is_such_a_member_is_refused_at_the_diff()
    {
        using var context = Contexts.Of<KeyThroughTheMember>();
        var model = context.Relational();

        var refusal = Assert.ThrowsExactly<InvalidOperationException>(() => context.GetService<IMigrationsModelDiffer>().GetDifferences(null, model)).Message;
        StringAssert.StartsWith(refusal, "The path 'Rating.Value' on Review goes past the property 'Rating' to 'Value'.");
        StringAssert.Contains(refusal, "x.Rating where the member stands by itself");
    }

    /// <summary>
    /// What stays as it was: a member under a conversion that keeps every value, and an enum
    /// under whatever its column needs. The bound text is what <c>11.0.0-preview.3</c> stores,
    /// the model and the snapshot EF Core scaffolds for it differ in nothing, and the last
    /// column is EF Core's query for the comparison on the property: the same number, and for a
    /// decimal another text, which is the difference the issue records as intended.
    /// </summary>
    [TestMethod]
    public void A_member_stored_under_a_conversion_that_keeps_it_is_bound_as_before()
    {
        using var context = Contexts.Of<Reviews.ThroughAMemberThatIsKept>();
        var review = context.GetService<IDesignTimeModel>().Model.FindEntityType(typeof(Review))!;

        foreach (var (name, _, bound, onTheProperty, query) in Reviews.Kept)
        {
            Assert.AreEqual(bound, review.FindDeclaration<PgExclusion>(name)!.Where!.Template.ToString(), name);
            if (onTheProperty is not null) Assert.AreEqual(query, Where(context, onTheProperty), name);
        }

        var differ = context.GetService<IMigrationsModelDiffer>();
        var (snapshot, code) = Snapshots.Of(context);
        var stored = context.GetService<IModelRuntimeInitializer>().Initialize(snapshot, designTime: true, validationLogger: null).GetRelationalModel();

        Assert.AreEqual(0, differ.GetDifferences(stored, context.Relational()).Count, code);
        Assert.AreEqual(0, differ.GetDifferences(context.Relational(), stored).Count, code);

        var created = differ.GetDifferences(null, context.Relational()).Sql();
        CollectionAssert.IsSubsetOf(
            new[]
            {
                """CREATE INDEX "IX_Review_Wide" ON "Review" ("Wide");""",
                """CREATE INDEX "IX_Review_Big" ON "Review" ("Big");""",
                """CREATE INDEX "IX_Review_Rank" ON "Review" ("Rank");""",
                """ALTER TABLE "Review" ADD CONSTRAINT big_is EXCLUDE USING gist ("During" WITH &&) WHERE ("Big" = 5);""",
                """ALTER TABLE "Review" ADD CONSTRAINT rank_is EXCLUDE USING gist ("During" WITH &&) WHERE ("Rank" = 1);""",
            },
            created);
    }

    /// <summary>
    /// A project that declared through such a member on <c>11.0.0-preview.3</c> has a snapshot
    /// with the member's path in it, and a database with the objects. The snapshot is read: it
    /// has no converter, and creates what that version created. The model itself no longer
    /// builds, and written as the refusal says it is the same objects but one: the key, a
    /// condition whose value the conversion does not change, and a condition kept as SQL
    /// scaffold nothing, up and down. The condition that compared 2.5 with a column of integers
    /// is rebuilt as the one EF Core's query writes.
    /// </summary>
    [TestMethod]
    public void A_snapshot_of_preview_3_through_such_a_member_is_read_and_is_the_model_on_the_property_but_for_the_wrong_condition()
    {
        // The premise: what that version took no longer builds.
        using (var before = Contexts.Of<Reviews.ThroughTheMember>())
            StringAssert.StartsWith(
                Assert.ThrowsExactly<InvalidOperationException>(() => before.GetService<IDesignTimeModel>().Model).Message,
                "The path 'Rating.Value' on Review goes past the property 'Rating' to 'Value'.");

        using var context = Contexts.Of<Reviews.OnTheProperty>();
        var differ = context.GetService<IMigrationsModelDiffer>();
        var stored = context.GetService<IModelRuntimeInitializer>()
            .Initialize(Snapshots.Compile(Reviews.ScaffoldedByPreview3), designTime: true, validationLogger: null).GetRelationalModel();

        // What the snapshot describes, statement for statement as preview.3 wrote them.
        CollectionAssert.AreEquivalent(
            new[]
            {
                """CREATE INDEX "IX_Review_Rating" ON "Review" ("Rating");""",
                """CREATE INDEX ix_counted ON "Review" ("Id") WHERE "Count" = 5;""",
                """CREATE INDEX ix_rated ON "Review" ("Id") WHERE "Rating" = 2.5;""",
                """ALTER TABLE "Review" ADD CONSTRAINT ex_above EXCLUDE USING gist ("During" WITH &&) WHERE ("Rating" > 2.5);""",
            },
            differ.GetDifferences(null, stored).Sql());

        CollectionAssert.AreEqual(
            new[] { "DROP INDEX ix_rated;", """CREATE INDEX ix_rated ON "Review" ("Id") WHERE "Rating" = 2;""" },
            differ.GetDifferences(stored, context.Relational()).Shape());
        CollectionAssert.AreEqual(
            new[] { "DROP INDEX ix_rated;", """CREATE INDEX ix_rated ON "Review" ("Id") WHERE "Rating" = 2.5;""" },
            differ.GetDifferences(context.Relational(), stored).Shape());
    }
}
