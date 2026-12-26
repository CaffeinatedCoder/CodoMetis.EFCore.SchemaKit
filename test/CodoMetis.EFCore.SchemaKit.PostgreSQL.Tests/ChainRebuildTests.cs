using CodoMetis.EFCore.SchemaKit.PostgreSQL.Tests.Harness;
using CodoMetis.EFCore.SchemaKit.Tests.Harness;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Metadata;
using Microsoft.EntityFrameworkCore.Migrations;

namespace CodoMetis.EFCore.SchemaKit.PostgreSQL.Tests;

/// <summary>
/// What a model snapshot of <c>11.0.0-preview.7</c> and before holds for a <c>??</c> inside a
/// <c>??</c> and for a concatenation inside a concatenation, read by this version (#519): the
/// text is another expression than the lambda is written as now, so the next migration drops
/// the index and creates it, once, and that index is the one EF Core's query is served by.
/// </summary>
[TestClass]
public sealed class ChainRebuildTests
{
    private static IRelationalModel Snapshot(DbContext context)
        => context.GetService<IModelRuntimeInitializer>()
            .Initialize(Snapshots.Of(context).Model, designTime: true, validationLogger: null)
            .GetRelationalModel();

    private static void AssertRebuilt<TBefore, TNow>(string[] up, string[] down)
        where TBefore : ITestModel
        where TNow : ITestModel
    {
        using var before = Contexts.Of<TBefore>();
        using var now = Contexts.Of<TNow>();
        var differ = now.GetService<IMigrationsModelDiffer>();
        var snapshot = Snapshot(before);

        // The two indexes in the order of their stored keys, which says nothing: each side sorted.
        // The drops stand ahead of the creates, as the lists below have them.
        AssertStatements(up, differ.GetDifferences(snapshot, now.Relational()).Sql(), "Up");
        AssertStatements(down, differ.GetDifferences(now.Relational(), snapshot).Sql(), "Down");

        // Once: the snapshot the migration leaves is the model.
        Assert.IsEmpty(differ.GetDifferences(Snapshot(now), now.Relational()));
        Assert.IsEmpty(differ.GetDifferences(now.Relational(), Snapshot(now)));
    }

    private static void AssertStatements(string[] expected, List<string> actual, string way)
    {
        Assert.AreEqual(string.Join("\n", expected.Order(StringComparer.Ordinal)), string.Join("\n", actual.Order(StringComparer.Ordinal)), way);

        var firstCreate = actual.FindIndex(statement => statement.StartsWith("CREATE", StringComparison.Ordinal));
        Assert.IsTrue(actual.Skip(firstCreate).All(statement => statement.StartsWith("CREATE", StringComparison.Ordinal)), $"{way}: {string.Join("\n", actual)}");
    }

    /// <summary>With a name the index keeps it: a drop and a create under the same name, each way.</summary>
    [TestMethod]
    public void A_named_index_stored_as_it_was_written_before_is_dropped_and_created_once()
        => AssertRebuilt<ChainModels.StoredBeforeWithNames, ChainModels.WithNames>(
            up:
            [
                "DROP INDEX ix_full;",
                "DROP INDEX ix_shown;",
                """CREATE INDEX ix_full ON name_tags (((("Title" || "Last") || coalesce("First", ''))));""",
                """CREATE INDEX ix_shown ON name_tags ((coalesce("Nick", "First", "Last")));""",
            ],
            down:
            [
                "DROP INDEX ix_full;",
                "DROP INDEX ix_shown;",
                """CREATE INDEX ix_full ON name_tags ((("Title" || ("Last" || coalesce("First", '')))));""",
                """CREATE INDEX ix_shown ON name_tags ((coalesce("Nick", coalesce("First", "Last"))));""",
            ]);

    /// <summary>
    /// A condition whose null test settles its column (#548) was stored with the test that a
    /// negated comparison gets: another text and the same rows. A drop and a create, each way.
    /// </summary>
    [TestMethod]
    public void An_index_with_a_condition_stored_before_a_null_test_settled_its_column_is_dropped_and_created_once()
        => AssertRebuilt<NormalizedModels.StoredBefore, NormalizedModels.Now>(
            up:
            [
                "DROP INDEX ix_line_settled;",
                """CREATE INDEX ix_line_settled ON order_lines ("Id") WHERE ("Count" IS NOT NULL AND "Count" <= 5);""",
            ],
            down:
            [
                "DROP INDEX ix_line_settled;",
                """CREATE INDEX ix_line_settled ON order_lines ("Id") WHERE ("Count" IS NOT NULL AND CASE WHEN "Count" > 5 THEN FALSE ELSE TRUE END);""",
            ]);

    /// <summary>
    /// Without a name the key is over the expression, and the default name is made of its
    /// letters: the chain's index gets another name, and the concatenation's keeps its own.
    /// </summary>
    [TestMethod]
    public void An_unnamed_index_stored_as_it_was_written_before_is_dropped_and_created_once()
        => AssertRebuilt<ChainModels.StoredBeforeWithoutNames, ChainModels.WithoutNames>(
            up:
            [
                """DROP INDEX "IX_name_tags_TitleLastcoalesceFirst";""",
                """DROP INDEX "IX_name_tags_coalesceNickcoalesceFirstLast";""",
                """CREATE INDEX "IX_name_tags_TitleLastcoalesceFirst" ON name_tags (((("Title" || "Last") || coalesce("First", ''))));""",
                """CREATE INDEX "IX_name_tags_coalesceNickFirstLast" ON name_tags ((coalesce("Nick", "First", "Last")));""",
            ],
            down:
            [
                """DROP INDEX "IX_name_tags_TitleLastcoalesceFirst";""",
                """DROP INDEX "IX_name_tags_coalesceNickFirstLast";""",
                """CREATE INDEX "IX_name_tags_TitleLastcoalesceFirst" ON name_tags ((("Title" || ("Last" || coalesce("First", '')))));""",
                """CREATE INDEX "IX_name_tags_coalesceNickcoalesceFirstLast" ON name_tags ((coalesce("Nick", coalesce("First", "Last"))));""",
            ]);

    /// <summary>
    /// SQL written by hand is cast beside a wider integer as a column is (#548), and so is a string in
    /// a column with a length that is converted to <c>object</c> (#537), whose index has the cast in its
    /// default name too. The texts before are what the published <c>11.0.0-preview.7</c> writes for the two
    /// lambdas (#661).
    /// </summary>
    [TestMethod]
    public void SQL_by_hand_and_a_joined_object_stored_before_their_cast_are_dropped_and_created_once()
        => AssertRebuilt<NormalizedModels.StoredWithoutACast, NormalizedModels.WithACast>(
            up:
            [
                "DROP INDEX ix_line_widened;",
                """DROP INDEX "IX_shipped_lines_CodecoalesceNick";""",
                """CREATE INDEX ix_line_widened ON shipped_lines ("Id") WHERE "Total" = CAST(("Count" + 1) AS bigint);""",
                """CREATE INDEX "IX_shipped_lines_CodecoalesceNicktext" ON shipped_lines ((("Code" || coalesce("Nick"::text, ''))));""",
            ],
            down:
            [
                "DROP INDEX ix_line_widened;",
                """DROP INDEX "IX_shipped_lines_CodecoalesceNicktext";""",
                """CREATE INDEX ix_line_widened ON shipped_lines ("Id") WHERE "Total" = ("Count" + 1);""",
                """CREATE INDEX "IX_shipped_lines_CodecoalesceNick" ON shipped_lines ((("Code" || coalesce("Nick", ''))));""",
            ]);

    /// <summary>
    /// Concatenations of strings in <c>jsonb</c> columns (#673), as the published <c>11.0.0-preview.7</c> writes them: one
    /// drop and one create for each whose text moved, the grouped ones with the rebuild #519 costs any such
    /// concatenation, and none for the text in front of a <c>jsonb</c>.
    /// </summary>
    [TestMethod]
    public void A_joined_jsonb_stored_as_it_was_written_before_is_dropped_and_created_once()
        => AssertRebuilt<ChainModels.JsonJoinedBefore, ChainModels.JsonJoined>(
            up:
            [
                "DROP INDEX ix_both;",
                "DROP INDEX ix_merged;",
                "DROP INDEX ix_number;",
                """CREATE INDEX ix_both ON forms (((("Json"::text || "Sent") || "Code")));""",
                """CREATE INDEX ix_merged ON forms ((("Json"::text || "Sent")));""",
                """CREATE INDEX ix_number ON forms (((("Total"::text || "Json") || "Code")));""",
            ],
            down:
            [
                "DROP INDEX ix_both;",
                "DROP INDEX ix_merged;",
                "DROP INDEX ix_number;",
                """CREATE INDEX ix_both ON forms ((("Json" || ("Sent" || "Code"))));""",
                """CREATE INDEX ix_merged ON forms ((("Json" || "Sent")));""",
                """CREATE INDEX ix_number ON forms ((("Total" || ("Json" || "Code"))));""",
            ]);

    /// <summary>
    /// A <c>??</c> over a required column is the column (#536), so its index takes the default name EF Core's
    /// own index on the column has. The published <c>11.0.0-preview.7</c> named it for the
    /// <c>coalesce</c> and created both (#661).
    /// </summary>
    [TestMethod]
    public void An_unnamed_fallback_over_a_required_column_takes_the_name_of_EF_Cores_index_on_it()
    {
        using var before = Contexts.Of<NormalizedModels.FallbackBesideHasIndexBefore>();
        CollectionAssert.AreEqual(
            new[] { """CREATE INDEX "IX_order_lines_coalesceCodenone" ON order_lines ((coalesce("Code", 'none')));""" },
            before.GetService<IMigrationsModelDiffer>().GetDifferences(null, before.Relational()).Sql());

        using var now = Contexts.Of<NormalizedModels.FallbackBesideHasIndex>();
        var refused = Assert.ThrowsExactly<SchemaValidationException>(
            () => now.GetService<IMigrationsModelDiffer>().GetDifferences(null, now.Relational()));
        Assert.AreEqual("SK1001", refused.Diagnostics.Single().Id);
        StringAssert.Contains(refused.Message, "IX_order_lines_Code");
    }
}
