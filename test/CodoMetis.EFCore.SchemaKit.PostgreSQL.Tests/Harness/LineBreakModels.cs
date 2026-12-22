using CodoMetis.EFCore.SchemaKit.Tests.Harness;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Metadata;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using Microsoft.EntityFrameworkCore.Migrations;

namespace CodoMetis.EFCore.SchemaKit.PostgreSQL.Tests.Harness;

/// <summary>A condition written by hand with a line break in it, as an index of its own.</summary>
/// <param name="Name">The index.</param>
/// <param name="Sql">The condition.</param>
/// <param name="Quoted">What the finding quotes, or null for a form that is let through.</param>
/// <param name="EscapeString">The text the finding says to write instead, where it says one.</param>
public sealed record LineBreakForm(string Name, string Sql, string? Quoted = null, string? EscapeString = null)
{
    public override string ToString() => Name;
}

/// <summary>Models with a line break in what a declared object's statement holds (#514).</summary>
public static class LineBreakModels
{
    public const string TwoLines = "first line\nsecond line";

    /// <summary>Each form with the line break inside a quote. The server's word for each is in <c>LineBreakLiveTests</c>.</summary>
    public static readonly LineBreakForm[] Refused =
    [
        new("plain", "\"Note\" = 'a\nb'", @"'a\nb'", @"E'a\nb'"),
        new("plain_crlf", "\"Note\" = 'a\r\nb'", @"'a\r\nb'", @"E'a\r\nb'"),
        new("plain_cr", "\"Note\" = 'a\rb'", @"'a\rb'", @"E'a\rb'"),
        new("doubled_quote", "\"Note\" = 'it''s\nb'", @"'it''s\nb'", @"E'it''s\nb'"),
        new("backslash", "\"Note\" = 'c:\\d\nb'", @"'c:\d\nb'", @"E'c:\\d\nb'"),
        new("escape", "\"Note\" = E'a\\tb\nc'", @"E'a\tb\nc'", @"E'a\tb\nc'"),
        new("escape_quote", "\"Note\" = e'it\\'s\nb'", @"e'it\'s\nb'", @"E'it''s\nb'"),
        new("escaped_break", "\"Note\" = E'a\\\n\\\\b\\\\'", @"E'a\\n\\b\\'", @"E'a\n\\b\x5C'"),
        new("escaped_backslash_quote", "\"Note\" = E'\\\\''\nb\\\\\\''", @"E'\\''\nb\\\''", @"E'\x5C''\nb\x5C'''"),
        new("backslash_at_the_end", "\"Note\" = 'a\nb\\'", @"'a\nb\'", @"E'a\nb\x5C'"),
        new("backslash_quote", "\"Note\" = $$\\'\nb$$", @"$$\'\nb$$", @"E'\x5C''\nb'"),
        new("dollar", "\"Note\" = $$it's\nb$$", @"$$it's\nb$$", @"E'it''s\nb'"),
        new("dollar_tag", "\"Note\" = $t$a$$\nb$t$", @"$t$a$$\nb$t$", @"E'a\x24\x24\nb'"),
        new("escaped_dollar", "\"Note\" = E'\\$t$\nb'", @"E'\$t$\nb'", @"E'\x24t\x24\nb'"),
        new("unicode", "\"Note\" = U&'\\0061\nb'", @"'\0061\nb'"),
        new("continued", "\"Note\" = 'a'\n'b\nc'", @"'b\nc'", @"E'b\nc'"),
        new("behind_a_comment", "/* it's */ \"Note\" = 'a\nb'", @"'a\nb'", @"E'a\nb'"),
        new("behind_a_line_comment", "\"Note\" -- it's\n = 'a\nb'", @"'a\nb'", @"E'a\nb'"),
    ];

    /// <summary>Each form with a line break outside every quote, or none that a script's lines end at.</summary>
    public static readonly LineBreakForm[] LetThrough =
    [
        new("between_words", "\"Note\" = 'a'\nAND \"RoleId\" > 1"),
        new("between_words_crlf", "\"Note\" = 'a'\r\nAND \"RoleId\" > 1"),
        new("line_comment", "\"Note\" = 'a' -- it's a \"note\"\nAND \"RoleId\" > 1"),
        new("block_comment", "\"Note\" = 'a' /* it's\n /* \"nested\n */ it's $$\n */ AND \"RoleId\" > 1"),
        new("literal_continued", "\"Note\" = 'a'\n'b'"),
        new("literal_continued_behind_a_comment", "\"Note\" = 'a' -- it's\n  'b'"),
        new("escape_continued", "\"Note\" = E'a\\'b'\n'c\\'d' AND\n\"RoleId\" > 1"),
        new("escape_string", "\"Note\" = E'a\\nb'\nAND \"RoleId\" > 1"),
        new("backslash_at_the_end", "\"RoleId\" > 1\nAND \"Note\" = 'c:\\'"),
        new("behind_a_backslash", "\"Note\" = 'c:\\'\nAND \"RoleId\" > 1"),
        new("dollar_on_one_line", "\"Note\" = $t$it's$t$\nAND \"RoleId\" > 1"),
        new("column", "\"Note\"\n=\n'a'"),
        // No line ends at one of these for EF Core's script, so nothing is written behind it.
        new("next_line", "\"Note\" = 'a\u0085b'"),
        new("line_separator", "\"Note\" = 'a\u2028b'"),
        new("vertical_tab", "\"Note\" = 'a\vb'"),
        new("form_feed", "\"Note\" = 'a\fb'"),
    ];

    public static EntityTypeBuilder<RoleGrant> Grants(ModelBuilder modelBuilder)
    {
        modelBuilder.DeclarePostgres(pg => [pg.RowConstraintFunction()]);
        return modelBuilder.Entity<RoleGrant>().ToTable("role_grants");
    }

    private static void Declare(ModelBuilder modelBuilder, IEnumerable<LineBreakForm> forms)
        => Grants(modelBuilder).DeclarePostgres(pg => [.. forms.Select(form => pg.BTree(x => x.RoleId, where: x => Sql.Raw<bool>(form.Sql), name: $"ix_{form.Name}"))]);

    public sealed class Bare : ITestModel
    {
        public static void Build(ModelBuilder modelBuilder) => Grants(modelBuilder);
    }

    public sealed class RefusedForms : ITestModel
    {
        public static void Build(ModelBuilder modelBuilder) => Declare(modelBuilder, Refused);
    }

    public sealed class LetThroughForms : ITestModel
    {
        public static void Build(ModelBuilder modelBuilder) => Declare(modelBuilder, LetThrough);
    }

    /// <summary>The issue's two declarations, an exclusion constraint with the same condition, and a key that holds such a text.</summary>
    public sealed class Scenario : ITestModel
    {
        public static void Build(ModelBuilder modelBuilder) => Grants(modelBuilder).DeclarePostgres(pg =>
        [
            pg.Unique(x => x.GranteeId, where: x => x.Note == TwoLines, name: "ux_two_lines"),
            pg.Exclusion(pg.Overlaps(x => x.Period), where: x => x.Note == TwoLines, name: "ex_two_lines"),
            pg.DeleteGuard("rc_two_lines", when: x => x.Note == TwoLines),
            pg.BTree(x => x.Note!.Replace(TwoLines, "x"), name: "ix_two_lines"),
        ]);
    }

    /// <summary><see cref="Scenario" /> as the finding says to write it.</summary>
    public sealed class ScenarioAsEscapeStrings : ITestModel
    {
        public static void Build(ModelBuilder modelBuilder) => Grants(modelBuilder).DeclarePostgres(pg =>
        [
            pg.Unique(x => x.GranteeId, where: x => Sql.Raw<bool>("{Note} = E'first line\\nsecond line'"), name: "ux_two_lines"),
            pg.Exclusion(pg.Overlaps(x => x.Period), where: x => Sql.Raw<bool>("{Note} = E'first line\\nsecond line'"), name: "ex_two_lines"),
            pg.DeleteGuard("rc_two_lines", when: x => Sql.Raw<bool>("{Note} = E'first line\\nsecond line'")),
            pg.BTree(x => Sql.Raw<string>("replace({Note}, E'first line\\nsecond line', 'x')"), name: "ix_two_lines"),
        ]);
    }

    /// <summary><see cref="RefusedForms" /> with each text as the finding says to write it, beside the column by its property.</summary>
    public sealed class RefusedFormsAsAdvised : ITestModel
    {
        // Of a literal that goes on behind a line break the finding rewrites the part that has one.
        public static readonly LineBreakForm[] Forms = [.. Refused.Where(form => form.EscapeString is not null && form.Name != "continued")];

        public static void Build(ModelBuilder modelBuilder) => Grants(modelBuilder).DeclarePostgres(pg =>
            [.. Forms.Select(form => pg.BTree(x => x.RoleId, where: x => Sql.Raw<bool>("{Note} = " + form.EscapeString), name: $"ix_{form.Name}"))]);
    }

    /// <summary>SQL by hand the kernel ends with a line break of its own, in a literal's path with two hyphens and a backslash at its end.</summary>
    public sealed class PathWithTwoHyphens : ITestModel
    {
        public static void Build(ModelBuilder modelBuilder) => Grants(modelBuilder).DeclarePostgres(pg =>
            [pg.BTree(x => x.GranteeId, where: x => x.RoleId > 1 && Sql.Raw<bool>("\"Note\" <> 'c:\\old--x\\'"), name: "ix")]);
    }

    /// <summary>The unique index with the line break made by <c>chr(10)</c>.</summary>
    public sealed class WithChr : ITestModel
    {
        public static void Build(ModelBuilder modelBuilder) => Grants(modelBuilder).DeclarePostgres(pg =>
            [pg.Unique(x => x.GranteeId, where: x => Sql.Raw<bool>("{Note} = 'first line' || chr(10) || 'second line'"), name: "ux_two_lines")]);
    }

    /// <summary>A line break in every name an object's statement holds: its own, the table's, a column's, a schema's, a collation's and an operator class's.</summary>
    public sealed class Names : ITestModel
    {
        public static void Build(ModelBuilder modelBuilder)
        {
            modelBuilder.DeclarePostgres(pg => [pg.RowConstraintFunction()]);
            var grants = modelBuilder.Entity<RoleGrant>().ToTable("role\ngrants", "the\r\nschema");
            grants.Property(x => x.Note).HasColumnName("no\nte");
            grants.DeclarePostgres(pg =>
            [
                pg.BTree([pg.Key(x => x.Note!).Collate("col\nlation", schema: "col\nschema").Ops(new BTreeOpClass("op\nclass") { Schema = "op\nschema" })], where: x => x.Note != null, name: "ix\nname"),
                pg.Exclusion(pg.Overlaps(x => x.Period), name: "ex\nname"),
                pg.DeleteGuard("rc\nname", functionSchema: "fn\nschema"),
                pg.Unique(x => x.GranteeId),
            ]);
            modelBuilder.DeclarePostgres(pg => [pg.RowConstraintFunction("fn\nschema")]);
        }
    }

    /// <summary>The index's own name alone.</summary>
    public sealed class NamedOverTwoLines : ITestModel
    {
        public static void Build(ModelBuilder modelBuilder) => Grants(modelBuilder).DeclarePostgres(pg => [pg.BTree(x => x.RoleId, name: "ix\nname")]);
    }

    /// <summary>A JSON name with a line break, which the dialect writes as a literal: one step down, and two.</summary>
    public sealed class JsonNames : ITestModel
    {
        public static void Build(ModelBuilder modelBuilder)
        {
            var people = JsonModels.People(modelBuilder);
            people.ComplexProperty(x => x.Prefs, prefs =>
            {
                prefs.Property(x => x.Nick).HasJsonPropertyName("ni\nck");
                prefs.ComplexProperty(x => x.Address, address => address.Property(x => x.City).HasJsonPropertyName("ci\nty"));
            });
            people.DeclarePostgres(pg => [pg.BTree(x => x.Prefs.Nick, name: "ix_nick"), pg.BTree(x => x.Name, where: x => x.Prefs.Address.City == "Berlin", name: "ix_city")]);
        }
    }

    /// <summary>The model as a snapshot holds it, written by EF Core's snapshot generator alone: scaffolded as a migration, the model is refused first.</summary>
    public static IModel WrittenSnapshot<TModel>() where TModel : ITestModel
    {
        using var context = Contexts.Of<TModel>();
        return context.GetService<IModelRuntimeInitializer>().Initialize(Snapshots.Written(context).Model, designTime: true, validationLogger: null);
    }
}

/// <summary>
/// A context with one migration, which creates everything <typeparamref name="TModel" /> declares, read
/// from its snapshot: a model that is refused as the context's own is a migration all the same,
/// as one an earlier version scaffolded is.
/// </summary>
public sealed class LineBreakSteps<TModel>(DbContextOptions<LineBreakSteps<TModel>> options) : DbContext(options)
    where TModel : ITestModel
{
    protected override void OnModelCreating(ModelBuilder modelBuilder) => LineBreakModels.Bare.Build(modelBuilder);

    internal static LineBreakSteps<TModel> Of(string? connection = null)
        => new(new DbContextOptionsBuilder<LineBreakSteps<TModel>>()
            .ConfigureWarnings(w => w.Ignore(CoreEventId.ManyServiceProvidersCreatedWarning, RelationalEventId.PendingModelChangesWarning))
            .UseNpgsql(connection ?? Contexts.Offline, o => o.UseSchemaKit())
            .Options);
}

/// <summary>What the differ scaffolds from nothing to the snapshot of <typeparamref name="TModel" />, and back.</summary>
public abstract class LineBreakStep<TModel> : Migration
    where TModel : ITestModel
{
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        using var context = Contexts.Of<LineBreakModels.Bare>();
        migrationBuilder.Operations.AddRange(context.GetService<IMigrationsModelDiffer>().GetDifferences(null, TargetModel.GetRelationalModel()));
    }

    public override IModel TargetModel => field ??= LineBreakModels.WrittenSnapshot<TModel>();
}

[DbContext(typeof(LineBreakSteps<LineBreakModels.RefusedForms>))]
[Migration("20261222100001_LineBreaks")]
public sealed class RefusedFormsMigration : LineBreakStep<LineBreakModels.RefusedForms>;

[DbContext(typeof(LineBreakSteps<LineBreakModels.LetThroughForms>))]
[Migration("20261222100001_LineBreaks")]
public sealed class LetThroughFormsMigration : LineBreakStep<LineBreakModels.LetThroughForms>;

[DbContext(typeof(LineBreakSteps<LineBreakModels.Scenario>))]
[Migration("20261222100001_LineBreaks")]
public sealed class ScenarioMigration : LineBreakStep<LineBreakModels.Scenario>;

[DbContext(typeof(LineBreakSteps<LineBreakModels.ScenarioAsEscapeStrings>))]
[Migration("20261222100001_LineBreaks")]
public sealed class ScenarioAsEscapeStringsMigration : LineBreakStep<LineBreakModels.ScenarioAsEscapeStrings>;

[DbContext(typeof(LineBreakSteps<LineBreakModels.WithChr>))]
[Migration("20261222100001_LineBreaks")]
public sealed class WithChrMigration : LineBreakStep<LineBreakModels.WithChr>;

[DbContext(typeof(LineBreakSteps<LineBreakModels.NamedOverTwoLines>))]
[Migration("20261222100001_LineBreaks")]
public sealed class NamedOverTwoLinesMigration : LineBreakStep<LineBreakModels.NamedOverTwoLines>;

[DbContext(typeof(LineBreakSteps<LineBreakModels.JsonNames>))]
[Migration("20261222100001_LineBreaks")]
public sealed class JsonNamesMigration : LineBreakStep<LineBreakModels.JsonNames>;
