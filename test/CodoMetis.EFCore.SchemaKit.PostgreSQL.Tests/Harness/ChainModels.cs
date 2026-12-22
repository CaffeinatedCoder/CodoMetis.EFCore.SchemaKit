using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace CodoMetis.EFCore.SchemaKit.PostgreSQL.Tests.Harness;

/// <summary>A name tag shows the nick, failing that the first name, failing that the last name.</summary>
public sealed class NameTag
{
    public int Id { get; set; }
    public string? Nick { get; set; }
    public string? First { get; set; }
    public string? Middle { get; set; }
    public string Last { get; set; } = "";
    public string Title { get; set; } = "";
}

/// <summary>
/// Indexes over a <c>??</c> inside a <c>??</c> and a concatenation inside a concatenation
/// (issue 519), each beside the form of two operands, which was always written as the query
/// writes it. Every index of a model is over another expression, so that a plan that names one
/// says which expression the planner matched.
/// </summary>
public static class ChainModels
{
    public const string Pair = "ix_name_tag_pair";
    public const string Shown = "ix_name_tag_shown";
    public const string FromTheLeft = "ix_name_tag_from_the_left";
    public const string TitleLast = "ix_name_tag_title_last";
    public const string Full = "ix_name_tag_full";

    private static EntityTypeBuilder<NameTag> NameTags(ModelBuilder modelBuilder)
        => modelBuilder.Entity<NameTag>().ToTable("name_tags");

    /// <summary>Each expression as the key of an index.</summary>
    public sealed class Keys : ITestModel
    {
        public static void Build(ModelBuilder modelBuilder) => NameTags(modelBuilder).DeclarePostgres(pg =>
        [
            pg.BTree(x => x.Nick ?? x.Last, name: Pair),
            pg.BTree(x => x.Nick ?? x.First ?? x.Last, name: Shown),
            pg.BTree(x => (x.First ?? x.Nick) ?? x.Title, name: FromTheLeft),
            pg.BTree(x => x.Title + x.Last, name: TitleLast),
            pg.BTree(x => x.Title + (x.Last + x.First), name: Full),
        ]);
    }

    /// <summary>Each expression in the condition of a partial index.</summary>
    public sealed class Conditions : ITestModel
    {
        public static void Build(ModelBuilder modelBuilder) => NameTags(modelBuilder).DeclarePostgres(pg =>
        [
            pg.BTree(x => x.Last, where: x => (x.Nick ?? x.Last) == "a", name: Pair),
            pg.BTree(x => x.Last, where: x => (x.Nick ?? x.First ?? x.Last) == "a", name: Shown),
            pg.BTree(x => x.Last, where: x => ((x.First ?? x.Nick) ?? x.Title) == "a", name: FromTheLeft),
            pg.BTree(x => x.Last, where: x => x.Title + x.Last == "a", name: TitleLast),
            pg.BTree(x => x.Last, where: x => x.Title + (x.Last + x.First) == "a", name: Full),
        ]);
    }

    /// <summary>The keys and a condition without names, for the golden corpus: a default name is built from the expression's letters.</summary>
    public sealed class Unnamed : ITestModel
    {
        public static void Build(ModelBuilder modelBuilder) => NameTags(modelBuilder).DeclarePostgres(pg =>
        [
            pg.BTree(x => x.Nick ?? x.First ?? x.Last),
            pg.BTree(x => (x.First ?? x.Nick) ?? x.Title),
            pg.BTree(x => x.Title + (x.Last + x.First)),
            pg.BTree(x => x.Id, where: x => (x.Nick ?? x.First ?? x.Middle) != "a" && x.Title + (x.Last + x.Nick) != "b"),
        ]);
    }

    // ── What a snapshot of 11.0.0-preview.7 holds, and the model that declares the same lambdas now ──

    /// <summary>The template the translator wrote for <c>x.Nick ?? x.First ?? x.Last</c> until issue 519: operand by operand.</summary>
    public const string FormerCoalesce = "coalesce({Nick}, coalesce({First}, {Last}))";

    /// <summary>The template it wrote for <c>x.Title + (x.Last + x.First)</c>: joined as it was grouped.</summary>
    public const string FormerConcatenation = "({Title} || ({Last} || coalesce({First}, '')))";

    private static PgIndex Stored(string template, string? name)
        => new PgIndex.BTree([new BTreeKey(new KeyTarget.Template(SqlTemplate.FromPlaceholders(template)))]) { Name = name };

    /// <summary>Two named indexes whose keys are the former templates, as the package's own text.</summary>
    public sealed class StoredBeforeWithNames : ITestModel
    {
        public static void Build(ModelBuilder modelBuilder)
            => NameTags(modelBuilder).DeclarePostgresUnchecked([Stored(FormerCoalesce, "ix_shown"), Stored(FormerConcatenation, "ix_full")]);
    }

    /// <summary>The same without names.</summary>
    public sealed class StoredBeforeWithoutNames : ITestModel
    {
        public static void Build(ModelBuilder modelBuilder)
            => NameTags(modelBuilder).DeclarePostgresUnchecked([Stored(FormerCoalesce, null), Stored(FormerConcatenation, null)]);
    }

    /// <summary>The two lambdas those templates were written for, with the same names.</summary>
    public sealed class WithNames : ITestModel
    {
        public static void Build(ModelBuilder modelBuilder) => NameTags(modelBuilder).DeclarePostgres(pg =>
        [
            pg.BTree(x => x.Nick ?? x.First ?? x.Last, name: "ix_shown"),
            pg.BTree(x => x.Title + (x.Last + x.First), name: "ix_full"),
        ]);
    }

    /// <summary>The two lambdas without names.</summary>
    public sealed class WithoutNames : ITestModel
    {
        public static void Build(ModelBuilder modelBuilder) => NameTags(modelBuilder).DeclarePostgres(pg =>
        [
            pg.BTree(x => x.Nick ?? x.First ?? x.Last),
            pg.BTree(x => x.Title + (x.Last + x.First)),
        ]);
    }
}
