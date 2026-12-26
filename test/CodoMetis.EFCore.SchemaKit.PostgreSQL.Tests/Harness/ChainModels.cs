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

/// <summary>An invoice's number is made of its tenant, its year and a text.</summary>
public sealed class Invoice
{
    public int Id { get; set; }
    public int TenantId { get; set; }
    public short Year { get; set; }
    public Guid Series { get; set; }
    public int? Branch { get; set; }
    public char Letter { get; set; }
    public string Prefix { get; set; } = "";
    public string Number { get; set; } = "";
}

/// <summary>A form as it came in, with strings in columns that are no text to the server.</summary>
public sealed class Form
{
    public int Id { get; set; }
    public int Total { get; set; }
    public string Json { get; set; } = "";
    public string Sent { get; set; } = "";
    public string? Answer { get; set; }
    public string Xml { get; set; } = "";
    public string Path { get; set; } = "";
    public string Code { get; set; } = "";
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

    /// <summary>Concatenations with no text in front, for the golden corpus (#656), beside those with one, whose text no cast is in.</summary>
    public sealed class NoTextInFront : ITestModel
    {
        public static void Build(ModelBuilder modelBuilder)
        {
            var five = 5;
            var minus = -5;
            object? none = null;
            modelBuilder.Entity<Invoice>().Property(x => x.Prefix).HasMaxLength(10);
            modelBuilder.Entity<Invoice>().ToTable("invoices").DeclarePostgres(pg =>
            [
                pg.BTree(x => x.TenantId + (x.Year + x.Number)),
                pg.BTree(x => x.Series + (x.TenantId + (x.Year + x.Number))),
                pg.BTree(x => five + (x.TenantId + x.Number)),
                pg.BTree(x => x.TenantId + x.Number),
                pg.BTree(x => x.Branch + (x.TenantId + x.Number)),
                pg.BTree(x => x.Letter + (x.TenantId + x.Number)),
                pg.BTree(x => x.Prefix + x.TenantId + x.Year),
                pg.BTree(x => (object)x.Prefix + (x.TenantId + x.Number)),
                pg.BTree(x => x.Number + x.TenantId + x.Year),
                pg.BTree(x => x.Id, where: x => x.TenantId + (x.Year + x.Number) != "120A"),

                // A negative value in front, an object that is a ?? of numbers, and one with a captured null in front of it.
                pg.BTree(x => minus + (x.Year + x.Number)),
                pg.BTree(x => ((object?)x.Branch ?? x.TenantId) + (x.Id + x.Prefix)),
                pg.BTree(x => (none ?? x.TenantId) + (x.Id + x.Number)),
            ]);
        }
    }

    /// <summary>Concatenations of a string that is no text to the server, for the golden corpus (#673), beside a number, a text and another of its kind.</summary>
    public sealed class StringsThatAreNoText : ITestModel
    {
        public static void Build(ModelBuilder modelBuilder) => modelBuilder.Entity<Form>(form =>
        {
            form.ToTable("forms");
            form.Property(x => x.Json).HasColumnType("jsonb");
            form.Property(x => x.Sent).HasColumnType("jsonb");
            form.Property(x => x.Answer).HasColumnType("jsonb");
            form.Property(x => x.Xml).HasColumnType("xml");
            form.Property(x => x.Path).HasColumnType("ltree");
            form.DeclarePostgres(pg =>
            [
                pg.BTree(x => x.Total + (x.Json + x.Code)),
                pg.BTree(x => x.Json + (x.Total + x.Code)),
                pg.BTree(x => x.Json + (x.Sent + x.Code)),
                pg.BTree(x => x.Code + x.Json),
                pg.BTree(x => x.Code + x.Answer),
                pg.BTree(x => (x.Answer ?? x.Json) + (x.Total + x.Code)),
                pg.BTree(x => x.Total + (x.Xml + x.Code)),
                pg.BTree(x => x.Xml + "-" + x.Code),
                pg.BTree(x => x.Path + (x.Total + x.Code)),
                pg.BTree(x => x.Id, where: x => x.Total + (x.Json + x.Code) != "5{}z"),
            ]);
        });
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

    private static EntityTypeBuilder<Form> Forms(ModelBuilder modelBuilder)
    {
        var forms = modelBuilder.Entity<Form>().ToTable("forms");
        forms.Property(x => x.Json).HasColumnType("jsonb");
        forms.Property(x => x.Sent).HasColumnType("jsonb");
        forms.Ignore(x => x.Answer).Ignore(x => x.Xml).Ignore(x => x.Path);
        return forms;
    }

    /// <summary>What the published <c>11.0.0-preview.7</c> writes for the lambdas of <see cref="JsonJoined" /> (#673): the first and the second are the lambda's value, and the third is a merge.</summary>
    public sealed class JsonJoinedBefore : ITestModel
    {
        public static void Build(ModelBuilder modelBuilder) => Forms(modelBuilder).DeclarePostgresUnchecked(
        [
            Stored("({Json} || ({Sent} || {Code}))", "ix_both"), Stored("({Total} || ({Json} || {Code}))", "ix_number"), Stored("({Json} || {Sent})", "ix_merged"),
            Stored("({Code} || {Json})", "ix_behind"),
        ]);
    }

    public sealed class JsonJoined : ITestModel
    {
        public static void Build(ModelBuilder modelBuilder) => Forms(modelBuilder).DeclarePostgres(pg =>
        [
            pg.BTree(x => x.Json + (x.Sent + x.Code), name: "ix_both"), pg.BTree(x => x.Total + (x.Json + x.Code), name: "ix_number"), pg.BTree(x => x.Json + x.Sent, name: "ix_merged"),
            pg.BTree(x => x.Code + x.Json, name: "ix_behind"),
        ]);
    }
}
