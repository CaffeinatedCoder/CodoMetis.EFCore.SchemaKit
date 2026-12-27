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
/// <param name="Written">The condition as the migration has it, where it is not the one that was written.</param>
/// <param name="Quoted">What the finding quotes, or null for a form that is no finding.</param>
public sealed record LineBreakForm(string Name, string Sql, string? Written = null, string? Quoted = null)
{
    public override string ToString() => Name;
}

/// <summary>Models with a line break in what a declared object's statement holds (#514).</summary>
public static class LineBreakModels
{
    public const string TwoLines = "first line\nsecond line";

    /// <summary>
    /// Each form with something inside a quote that not every way of applying carries, and what it is
    /// written as. That the two are one object is the server's word, in <c>LineBreakLiveTests</c>.
    /// </summary>
    public static readonly LineBreakForm[] Carried =
    [
        new("plain", "\"Note\" = 'a\nb'", @"""Note"" = E'a\nb'"),
        new("plain_crlf", "\"Note\" = 'a\r\nb'", @"""Note"" = E'a\r\nb'"),
        new("plain_cr", "\"Note\" = 'a\rb'", @"""Note"" = E'a\rb'"),
        new("doubled_quote", "\"Note\" = 'it''s\nb'", @"""Note"" = E'it''s\nb'"),
        new("backslash", "\"Note\" = 'c:\\d\nb'", @"""Note"" = E'c:\\d\nb'"),
        new("escape", "\"Note\" = E'a\\tb\nc'", @"""Note"" = E'a\tb\nc'"),
        new("escape_quote", "\"Note\" = e'it\\'s\nb'", @"""Note"" = E'it\'s\nb'"),
        new("escaped_break", "\"Note\" = E'a\\\n\\\\b\\\\'", @"""Note"" = E'a\n\\b\\'"),
        new("escaped_separator", "\"Note\" = E'a\\\u2028b'", @"""Note"" = E'a\u2028b'"),
        new("escaped_backslash_quote", "\"Note\" = E'\\\\''\nb\\\\\\''", @"""Note"" = E'\\''\nb\\\''"),
        new("backslash_at_the_end", "\"Note\" = 'a\nb\\'", @"""Note"" = E'a\nb\\'"),
        new("behind_a_backslash", "\"Note\" = 'c:\\'\nOR \"Note\" = 'a\nb'", "\"Note\" = E'c:\\\\'\nOR \"Note\" = E'a\\nb'"),
        new("backslash_quote", "\"Note\" = $$\\'\nb$$", @"""Note"" = E'\\''\nb'"),
        new("dollar", "\"Note\" = $$it's\nb$$", @"""Note"" = E'it''s\nb'"),
        new("dollar_tag", "\"Note\" = $t$a$$\nb$t$", @"""Note"" = E'a$$\nb'"),
        new("escaped_dollar", "\"Note\" = E'\\$t$\nb'", @"""Note"" = E'$t$\nb'"),
        new("dollar_tag_of_letters", "\"Note\" = $ä$it's\nb$ä$", @"""Note"" = E'it''s\nb'"),
        new("unicode_in_lower_case", "\"Note\" = u&'\\0061\nb'", @"""Note"" = u&'\0061\000Ab'"),
        new("unicode", "\"Note\" = U&'\\0061\nb'", @"""Note"" = U&'\0061\000Ab'"),
        new("continued", "\"Note\" = 'a'\n'b\nc'", @"""Note"" = E'ab\nc'"),
        new("continued_behind_a_short_escape", "\"Note\" = E'x\ny\\x4'\n'1'", @"""Note"" = E'x\ny\x041'"),
        new("continued_behind_a_short_octal", "\"Note\" = E'x\ny\\1' -- c\n'1'", @"""Note"" = E'x\ny\0011'"),
        new("continued_behind_an_escape_without_a_digit", "\"Note\" = E'x\ny\\x'\n'41'", @"""Note"" = E'x\nyx41'"),
        new("continued_behind_an_escaped_backslash", "\"Note\" = E'x\ny\\\\1'\n'1'", @"""Note"" = E'x\ny\\11'"),
        new("continued_behind_a_separator", "\"Note\" = 'a' -- \u2028\n'b'", @"""Note"" = E'ab'"),
        new("behind_a_comment", "/* it's */ \"Note\" = 'a\nb'", @"/* it's */ ""Note"" = E'a\nb'"),
        new("behind_a_line_comment", "\"Note\" -- it's\n = 'a\nb'", "\"Note\" -- it's\n = E'a\\nb'"),
        new("ahead_of_a_comment", "\"Note\" = 'a\nb' -- c", "\"Note\" = E'a\\nb' -- c\n"),
        new("behind_a_word", "\"Note\" LIKE'a\nb'", @"""Note"" LIKE E'a\nb'"),
        new("next_line", "\"Note\" = 'a\u0085b'", @"""Note"" = E'a\u0085b'"),
        new("line_separator", "\"Note\" = 'a\u2028b'", @"""Note"" = E'a\u2028b'"),
        new("paragraph_separator", "\"Note\" = $$a\u2029b$$", @"""Note"" = E'a\u2029b'"),
        new("separator_of_code_points", "\"Note\" = U&'\\0061\u2028'", @"""Note"" = U&'\0061\2028'"),
        new("next_line_in_a_comment", "\"Note\" = 'a' /* \u0085 */", "\"Note\" = 'a' /*   */"),
        new("separators_in_comments", "\"Note\" = 'a' /* \u2028 it's\n $EF$ */ OR \"RoleId\" > 1 -- \u0085\n", "\"Note\" = 'a' /*   it's\n  EF$ */ OR \"RoleId\" > 1 --  \n"),
        new("scripts_tag", "\"Note\" = '$EF$'", @"""Note"" = E'\x24EF$'"),
        new("scripts_tag_twice", "\"Note\" = '$EF$EF$ \\'", @"""Note"" = E'\x24EF\x24EF$ \\'"),
        new("scripts_tag_escaped", "\"Note\" = E'\\$EF$'", @"""Note"" = E'\x24EF$'"),
        new("scripts_tag_as_a_quote", "\"Note\" = $EF$it's$EF$", @"""Note"" = E'it''s'"),
        new("scripts_tag_of_code_points", "\"Note\" = U&'\\0061$EF$'", @"""Note"" = U&'\0061\0024EF$'"),
        .. Backslashes,
    ];

    /// <summary>
    /// Each form with a backslash in a literal, which a session with <c>standard_conforming_strings</c> off
    /// reads as an escape unless the literal is one, and what it is written as (#737).
    /// </summary>
    public static LineBreakForm[] Backslashes =>
    [
        new("slash_path", @"""Note"" = 'c:\temp'", @"""Note"" = E'c:\\temp'"),
        new("slash_at_the_end", "\"RoleId\" > 1\nAND \"Note\" = 'c:\\'", "\"RoleId\" > 1\nAND \"Note\" = E'c:\\\\'"),
        new("slash_ahead_of_words", "\"Note\" = 'c:\\'\nAND \"RoleId\" > 1", "\"Note\" = E'c:\\\\'\nAND \"RoleId\" > 1"),
        new("slash_ahead_of_a_quote", @"""Note"" = 'it\''s'", @"""Note"" = E'it\\''s'"),
        new("slash_twice", @"""Note"" = '\\host\new'", @"""Note"" = E'\\\\host\\new'"),
        new("slash_behind_a_word", @"""Note"" LIKE'\d%'", @"""Note"" LIKE E'\\d%'"),
        new("slash_behind_a_type", @"""Note"" = text 'a\tb'", @"""Note"" = text E'a\\tb'"),
        new("slash_in_two_parts", "\"Note\" = 'a\\t'\n'b\\n'", @"""Note"" = E'a\\tb\\n'"),
        new("slash_in_the_second_part", "\"Note\" = 'a' -- c\n'\\101'", @"""Note"" = E'a\\101'"),
        new("slash_in_a_national_text", @"""Note"" = N'a\tb'", @"""Note"" = nchar E'a\\tb'"),
        new("slash_in_a_national_text_with_a_quote", @"""Note"" = N'it''s \d $EF$'", @"""Note"" = nchar E'it''s \\d \x24EF$'"),
        new("slash_behind_national", @"""Note"" LIKE n'a\tb'", @"""Note"" LIKE nchar E'a\\tb'"),
        .. BackslashesAsTheyAre,
    ];

    /// <summary>Each form whose backslash means one thing in every session: what has no escapes, or its own, and is written as it was.</summary>
    public static LineBreakForm[] BackslashesAsTheyAre =>
    [
        .. from form in new LineBreakForm[]
           {
               new("slash_escape", @"""Note"" = E'a\tb'"),
               new("slash_escape_doubled", @"""Note"" = e'c:\\temp' OR ""Note"" = E'it\'s'"),
               new("slash_escape_in_two_parts", "\"Note\" = E'a\\t'\n'\\tb'"),
               new("slash_dollar", @"""Note"" = $$c:\temp$$ OR ""Note"" = $t$it's \$t$"),
               new("slash_in_a_comment", @"""Note"" = 'a' /* it's c:\temp */ AND ""RoleId"" > 1"),
           }
           select form with { Written = form.Sql },
    ];

    /// <summary>Each form with a line break inside a quote that nothing writes otherwise: the findings of <c>SK4001</c>.</summary>
    public static readonly LineBreakForm[] Refused =
    [
        new("national", "\"Note\" = N'a\nb'", Quoted: @"N'a\nb'"),
        new("national_in_lower_case", "\"Note\" = n'a\nb'", Quoted: @"n'a\nb'"),
        new("escape_character", "\"Note\" = U&'!0061\nb' UESCAPE '!'", Quoted: @"U&'!0061\nb'"),
        new("escape_character_behind_comments", "\"Note\" = U&'!0061\nb' /* a /* b */ c */ -- d\n uescape '!'", Quoted: @"U&'!0061\nb'"),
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
        new("dollar_on_one_line", "\"Note\" = $t$it's$t$\nAND \"RoleId\" > 1"),
        new("column", "\"Note\"\n=\n'a'"),
        // No line ends at one of these, for EF Core's script or for C#.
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

    public sealed class CarriedForms : ITestModel
    {
        public static void Build(ModelBuilder modelBuilder) => Declare(modelBuilder, Carried);
    }

    public sealed class BackslashForms : ITestModel
    {
        public static void Build(ModelBuilder modelBuilder) => Declare(modelBuilder, Backslashes);
    }

    /// <summary>A path with a backslash in a lambda of every kind of object, and in a key.</summary>
    public sealed class BackslashScenario : ITestModel
    {
        public const string Path = @"c:\temp";

        public static void Build(ModelBuilder modelBuilder)
        {
            Grants(modelBuilder).DeclarePostgres(pg =>
            [
                pg.Unique(x => x.GranteeId, where: x => x.Note == Path, name: "ux_path"),
                pg.Exclusion(pg.Overlaps(x => x.Period), where: x => x.Note == Path, name: "ex_path"),
                pg.DeleteGuard("rc_path", when: x => x.Note == Path),
                pg.BTree(x => x.Note!.Replace(@"\t", "/"), name: "ix_path"),
            ]);

            // A JSON name, which the dialect writes as a literal: one step down, and two.
            var people = JsonModels.People(modelBuilder);
            people.ComplexProperty(x => x.Prefs, prefs =>
            {
                prefs.Property(x => x.Nick).HasJsonPropertyName(@"n\t");
                prefs.ComplexProperty(x => x.Address, address => address.Property(x => x.City).HasJsonPropertyName(@"c\101"));
            });
            people.DeclarePostgres(pg => [pg.BTree(x => x.Prefs.Nick, name: "ix_nick"), pg.BTree(x => x.Name, where: x => x.Prefs.Address.City == "Berlin", name: "ix_city")]);
        }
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

    /// <summary><see cref="RefusedForms" /> as the finding says to write them.</summary>
    public sealed class RefusedFormsAsAdvised : ITestModel
    {
        public static readonly LineBreakForm[] Forms =
        [
            new("national", @"""Note"" = E'a\nb'"), new("national_in_lower_case", @"""Note"" = E'a\nb'"),
            new("escape_character", @"""Note"" = E'a\nb'"), new("escape_character_behind_comments", @"""Note"" = E'a\nb'"),
        ];

        public static void Build(ModelBuilder modelBuilder) => Declare(modelBuilder, Forms);
    }

    /// <summary>SQL by hand the kernel ends with a line break of its own, in a literal's path with two hyphens and a backslash at its end.</summary>
    public sealed class PathWithTwoHyphens : ITestModel
    {
        public static void Build(ModelBuilder modelBuilder) => Grants(modelBuilder).DeclarePostgres(pg =>
            [pg.BTree(x => x.GranteeId, where: x => x.RoleId > 1 && Sql.Raw<bool>("\"Note\" <> 'c:\\old--x\\'"), name: "ix")]);
    }

    /// <summary>A name PostgreSQL would shorten, on an index whose text is written otherwise and ends with a comment.</summary>
    public sealed class WithANameTooLong : ITestModel
    {
        public static readonly string Name = new('n', 64);

        public static void Build(ModelBuilder modelBuilder) => Grants(modelBuilder).DeclarePostgres(pg =>
            [pg.BTree(x => x.GranteeId, where: x => Sql.Raw<bool>("{Note} = 'a\nb' -- c"), name: Name)]);
    }

    /// <summary>A quote nothing writes otherwise in each part of each kind of object.</summary>
    public sealed class RefusedParts : ITestModel
    {
        public static void Build(ModelBuilder modelBuilder) => Grants(modelBuilder).DeclarePostgres(pg =>
        [
            pg.BTree(x => Sql.Raw<string>("replace({Note}, N'a\nb', 'x')"), where: x => Sql.Raw<bool>("{Note} = N'a\nb'"), name: "ix"),
            pg.Exclusion(pg.Equal(x => Sql.Raw<string>("replace({Note}, N'a\nb', 'x')")).Overlaps(x => x.Period), where: x => Sql.Raw<bool>("{Note} = N'a\nb'"), name: "ex"),
            pg.DeleteGuard("rc", when: x => Sql.Raw<bool>("{Note} = N'a\nb'")),
        ]);
    }

    /// <summary>U+2028 in a literal nothing writes otherwise.</summary>
    public sealed class CharacterInANationalText : ITestModel
    {
        public static void Build(ModelBuilder modelBuilder) => Grants(modelBuilder).DeclarePostgres(pg =>
            [pg.BTree(x => x.RoleId, where: x => Sql.Raw<bool>("{Note} = N'a\u2028b'"), name: "ix")]);
    }

    /// <summary>A column between two hyphens, which are no comment, ahead of a quote nothing writes otherwise.</summary>
    public sealed class AColumnBetweenHyphens : ITestModel
    {
        public static void Build(ModelBuilder modelBuilder) => Grants(modelBuilder).DeclarePostgres(pg =>
            [pg.BTree(x => x.RoleId, where: x => Sql.Raw<bool>("{RoleId} -{GranteeId}- 1 > 0 AND {Note} = N'a\nb'"), name: "ix")]);
    }

    /// <summary>A quote nothing writes otherwise twice in one condition, with a column's placeholder between.</summary>
    public sealed class TheSameTextTwice : ITestModel
    {
        public static void Build(ModelBuilder modelBuilder) => Grants(modelBuilder).DeclarePostgres(pg =>
            [pg.BTree(x => x.RoleId, where: x => Sql.Raw<bool>("{Note} = N'a\nb' OR lower({Note}) = N'a\nb'"), name: "ix")]);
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

    /// <summary>One object of each kind with a line break in its own name and nowhere else.</summary>
    public sealed class OwnNames : ITestModel
    {
        public static void Build(ModelBuilder modelBuilder) => Grants(modelBuilder).DeclarePostgres(pg =>
            [pg.BTree(x => x.RoleId, name: "ix\nname"), pg.Exclusion(pg.Overlaps(x => x.Period), name: "ex\nname"), pg.DeleteGuard("rc\nname")]);
    }

    /// <summary><see cref="OwnNames" /> on a table in a schema the search path does not have.</summary>
    public sealed class OwnNamesInGrants : ITestModel
    {
        public static void Build(ModelBuilder modelBuilder)
        {
            OwnNames.Build(modelBuilder);
            modelBuilder.Entity<RoleGrant>().ToTable("role_grants", "grants");
        }
    }

    /// <summary>The table of <see cref="OwnNamesInGrants" /> alone.</summary>
    public sealed class BareInGrants : ITestModel
    {
        public static void Build(ModelBuilder modelBuilder) => Grants(modelBuilder).ToTable("role_grants", "grants");
    }

    /// <summary>An index built outside a transaction, with what not every way carries in its condition and its name.</summary>
    public sealed class Concurrent : ITestModel
    {
        public const string Name = "ix\u0085\u2028over\nlines\u2029";

        public static void Build(ModelBuilder modelBuilder) => Grants(modelBuilder).DeclarePostgres(pg =>
            [pg.BTree(x => x.RoleId, where: x => x.Note == "first line\nsecond\u2028line", concurrently: true, name: Name)]);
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

[DbContext(typeof(LineBreakSteps<LineBreakModels.CarriedForms>))]
[Migration("20261222100001_LineBreaks")]
public sealed class CarriedFormsMigration : LineBreakStep<LineBreakModels.CarriedForms>;

[DbContext(typeof(LineBreakSteps<LineBreakModels.BackslashForms>))]
[Migration("20261222100001_LineBreaks")]
public sealed class BackslashFormsMigration : LineBreakStep<LineBreakModels.BackslashForms>;

[DbContext(typeof(LineBreakSteps<LineBreakModels.BackslashScenario>))]
[Migration("20261222100001_LineBreaks")]
public sealed class BackslashScenarioMigration : LineBreakStep<LineBreakModels.BackslashScenario>;

[DbContext(typeof(LineBreakSteps<LineBreakModels.WithChr>))]
[Migration("20261222100001_LineBreaks")]
public sealed class WithChrMigration : LineBreakStep<LineBreakModels.WithChr>;

[DbContext(typeof(LineBreakSteps<LineBreakModels.NamedOverTwoLines>))]
[Migration("20261222100001_LineBreaks")]
public sealed class NamedOverTwoLinesMigration : LineBreakStep<LineBreakModels.NamedOverTwoLines>;

[DbContext(typeof(LineBreakSteps<LineBreakModels.Concurrent>))]
[Migration("20261222100001_LineBreaks")]
public sealed class ConcurrentMigration : LineBreakStep<LineBreakModels.Concurrent>;

[DbContext(typeof(LineBreakSteps<LineBreakModels.JsonNames>))]
[Migration("20261222100001_LineBreaks")]
public sealed class JsonNamesMigration : LineBreakStep<LineBreakModels.JsonNames>;
